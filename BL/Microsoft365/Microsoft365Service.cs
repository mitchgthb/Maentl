using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BL.Work;
using DTO;
using Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BL.Microsoft365
{
    /// <summary>The signed-in user's own connection, without its tokens. Connecting again gives another ConnectedAt.</summary>
    public sealed record MicrosoftAccount365(Guid Id, DateTime ConnectedAt, bool ReconnectNeeded);

    public interface IMicrosoft365Service
    {
        Task<FirmMicrosoft365Response> GetFirmAsync();
        Task<FirmMicrosoft365Response> SwitchOnAsync(FirmMicrosoft365Request request);

        /// <summary>Withdraws it for the whole firm: every stored connection is deleted with it.</summary>
        Task SwitchOffAsync();

        Task<MyMicrosoft365Response> GetMineAsync();

        /// <summary>The address to sign in at, and the pending sign-in for the person's own browser to keep.</summary>
        Task<(string Url, string Pending)> StartAsync(CancellationToken ct = default);

        Task<MyMicrosoft365Response> CompleteAsync(string code, string state, string? pending, CancellationToken ct = default);

        /// <summary>Asks Microsoft whether the connection still works.</summary>
        Task<MyMicrosoft365Response> CheckAsync(CancellationToken ct = default);

        /// <summary>Opts out: the stored connection is deleted.</summary>
        Task DisconnectAsync();

        /// <summary>Null when this person has no connection. For use inside Midiora only.</summary>
        Task<MicrosoftAccount365?> GetAccountAsync(CancellationToken ct = default);

        /// <summary>
        /// An access token for the signed-in user's own account; null when there is none (any more), and then the
        /// connection is marked. For use inside Midiora only: it must never reach an answer or a log.
        /// </summary>
        Task<string?> AccessAsync(bool renew, CancellationToken ct = default);
    }

    /// <summary>
    /// The connection with a firm's own Microsoft 365. Off until a firm admin names the firm's directory;
    /// then each person connects their own account or doesn't. So a stolen token opens one person's
    /// calendar and mail details, never the firm's.
    /// - Tokens are stored encrypted for one person (KeyProtection): a copy of the database opens none,
    ///   and one copied to a colleague's row does not open either.
    /// - Every connection hangs on the firm's row (MicrosoftDirectory). Deleting that row deletes them all
    ///   in the same statement, and one being made at that moment is refused by the database.
    /// </summary>
    public sealed class Microsoft365Service(
        MaentlDbContext db, ITenantProvider tenant, IMicrosoftIdentity microsoft, IDataProtectionProvider protection, TimeProvider clock) : IMicrosoft365Service
    {
        public static readonly TimeSpan SignInTime = TimeSpan.FromMinutes(10);

        /// <summary>The directory of personal Microsoft accounts: anybody's, so never a firm's.</summary>
        private static readonly Guid PersonalAccounts = Guid.Parse("9188040d-6c67-4c5b-b112-36a304b66dad");

        private sealed record Pending(string State, string CodeVerifier, Guid DirectoryId, DateTimeOffset ExpiresAt);

        // ---------- The firm ----------

        public async Task<FirmMicrosoft365Response> GetFirmAsync()
        {
            var firm = await db.MicrosoftDirectories.AsNoTracking().SingleOrDefaultAsync();
            return new FirmMicrosoft365Response(microsoft.IsConfigured, firm?.DirectoryId, firm?.SwitchedOnAt,
                firm is not null && microsoft.IsConfigured ? microsoft.ApprovalUrl(firm.DirectoryId) : null);
        }

        public async Task<FirmMicrosoft365Response> SwitchOnAsync(FirmMicrosoft365Request request)
        {
            RequireConfigured();
            var directory = request.DirectoryId!.Value;
            if (directory == Guid.Empty || directory == PersonalAccounts)
                throw DomainException.Invalid("This is not the directory (tenant) id of a firm.");

            var firm = await db.MicrosoftDirectories.SingleOrDefaultAsync();
            if (firm is not null && firm.DirectoryId != directory)
                throw DomainException.Conflict("Microsoft 365 is on for another directory. Switch it off first; everyone then connects again.");
            if (firm is null)
            {
                db.MicrosoftDirectories.Add(new MicrosoftDirectory
                {
                    TenantId = tenant.TenantId ?? throw new InvalidOperationException("No tenant."),
                    DirectoryId = directory,
                    SwitchedOnAt = clock.GetUtcNow().UtcDateTime,
                });
                await db.SaveChangesAsync();
            }
            return await GetFirmAsync();
        }

        public async Task SwitchOffAsync()
        {
            // Also when this installation is no longer registered at Microsoft: withdrawing always works.
            if (await db.MicrosoftDirectories.SingleOrDefaultAsync() is not { } firm) return;
            db.MicrosoftDirectories.Remove(firm);
            await db.SaveChangesAsync();
        }

        // ---------- One person ----------

        private IQueryable<MicrosoftConnection> Mine
        {
            get
            {
                var me = CurrentUser.Id(tenant);
                return db.MicrosoftConnections.Where(c => c.UserId == me);
            }
        }

        public async Task<MyMicrosoft365Response> GetMineAsync()
        {
            if (await Mine.AsNoTracking().SingleOrDefaultAsync() is { } mine)
                return new MyMicrosoft365Response(mine.ReconnectNeeded ? MicrosoftStatus.ReconnectNeeded : MicrosoftStatus.Connected, mine.AccountName, mine.ConnectedAt);
            var on = microsoft.IsConfigured && await db.MicrosoftDirectories.AnyAsync();
            return new MyMicrosoft365Response(on ? MicrosoftStatus.NotConnected : MicrosoftStatus.Off, null, null);
        }

        public async Task<(string Url, string Pending)> StartAsync(CancellationToken ct = default)
        {
            var directory = await DirectoryAsync(ct);
            var signIn = await microsoft.StartAsync(directory, ct);
            var pending = new Pending(signIn.State, signIn.CodeVerifier, directory, clock.GetUtcNow() + SignInTime);
            return (signIn.Url, Protector("SignIn").Protect(JsonSerializer.Serialize(pending)));
        }

        public async Task<MyMicrosoft365Response> CompleteAsync(string code, string state, string? pending, CancellationToken ct = default)
        {
            // Only the sign-in this person started, in this browser, a moment ago. Otherwise someone could
            // let a colleague finish theirs, and connect the wrong mailbox.
            if (Open(pending) is not { } started || started.ExpiresAt < clock.GetUtcNow()
                || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(started.State), Encoding.UTF8.GetBytes(state)))
                throw DomainException.Invalid("This sign-in is not the one you started here, or it took too long. Connect again.");
            if (started.DirectoryId != await DirectoryAsync(ct))
                throw DomainException.Conflict("Your firm changed its Microsoft 365 settings. Connect again.");

            var account = await microsoft.RedeemAsync(started.DirectoryId, code, started.CodeVerifier, ct);
            if (account.DirectoryId != started.DirectoryId)
                throw DomainException.Forbidden("This account is not in your firm's Microsoft 365.");

            var mine = await Mine.SingleOrDefaultAsync(ct);
            if (mine is null) db.MicrosoftConnections.Add(mine = new MicrosoftConnection { UserId = CurrentUser.Id(tenant) });
            mine.DirectoryId = account.DirectoryId;
            mine.MicrosoftUserId = account.UserId;
            mine.AccountName = account.Name;
            mine.Tokens = Protect(account.Tokens);
            mine.ReconnectNeeded = false;
            mine.ConnectedAt = clock.GetUtcNow().UtcDateTime;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
            {
                throw DomainException.Conflict("Your firm just switched Microsoft 365 off.");
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                throw DomainException.Conflict("This Microsoft account is already connected in Midiora. Sign in with your own account.");
            }
            return await GetMineAsync();
        }

        public async Task<MyMicrosoft365Response> CheckAsync(CancellationToken ct = default)
        {
            RequireConfigured();
            if (await GetAccountAsync(ct) is null) throw DomainException.NotFound("Connection");
            await AccessAsync(renew: true, ct);
            return await GetMineAsync();
        }

        public async Task<MicrosoftAccount365?> GetAccountAsync(CancellationToken ct = default) =>
            microsoft.IsConfigured
                ? await Mine.AsNoTracking().Select(c => new MicrosoftAccount365(c.Id, c.ConnectedAt, c.ReconnectNeeded)).SingleOrDefaultAsync(ct)
                : null;

        public async Task<string?> AccessAsync(bool renew, CancellationToken ct = default)
        {
            var mine = await Mine.AsNoTracking().SingleOrDefaultAsync(ct);
            if (mine is null || mine.ReconnectNeeded) return null;

            var tokens = Unprotect(mine.Tokens);
            var access = tokens is null ? null : await microsoft.RefreshAsync(mine.DirectoryId, tokens, renew, ct);
            // Only the row that was read: one that was deleted or replaced meanwhile stays as it is.
            var same = Mine.Where(c => c.Id == mine.Id && c.Tokens == mine.Tokens);
            if (access is null)
                await same.ExecuteUpdateAsync(set => set.SetProperty(c => c.ReconnectNeeded, true), ct);
            else if (!access.Tokens.Cache.AsSpan().SequenceEqual(tokens!.Cache))
            {
                var renewed = Protect(access.Tokens);
                await same.ExecuteUpdateAsync(set => set.SetProperty(c => c.Tokens, renewed), ct);
            }
            return access?.AccessToken;
        }

        public async Task DisconnectAsync()
        {
            if (await Mine.SingleOrDefaultAsync() is not { } mine) return;
            db.MicrosoftConnections.Remove(mine);
            await db.SaveChangesAsync();
        }

        private void RequireConfigured()
        {
            if (!microsoft.IsConfigured) throw DomainException.Conflict("Microsoft 365 is not available in this installation.");
        }

        private async Task<Guid> DirectoryAsync(CancellationToken ct)
        {
            RequireConfigured();
            return await db.MicrosoftDirectories.Select(d => (Guid?)d.DirectoryId).SingleOrDefaultAsync(ct)
                   ?? throw DomainException.Conflict("Your firm has not switched Microsoft 365 on.");
        }

        // ---------- Encryption ----------

        private IDataProtector Protector(string purpose) =>
            protection.CreateProtector("Maentl.Microsoft365", purpose, tenant.TenantId.ToString()!, CurrentUser.Id(tenant).ToString());

        private string Protect(MicrosoftTokens tokens) => Protector("Tokens").Protect(JsonSerializer.Serialize(tokens));

        /// <summary>Null when it does not open: not made for this person, or its key is gone. Connecting again solves both.</summary>
        private MicrosoftTokens? Unprotect(string stored)
        {
            try
            {
                return JsonSerializer.Deserialize<MicrosoftTokens>(Protector("Tokens").Unprotect(stored));
            }
            catch (CryptographicException)
            {
                return null;
            }
        }

        private Pending? Open(string? pending)
        {
            if (string.IsNullOrEmpty(pending)) return null;
            try
            {
                return JsonSerializer.Deserialize<Pending>(Protector("SignIn").Unprotect(pending));
            }
            catch (CryptographicException)
            {
                return null;
            }
        }
    }
}
