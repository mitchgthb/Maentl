using System.ComponentModel.DataAnnotations;
using BL;
using BL.Firms;
using DTO;

namespace Maentl.Commands
{
    /// <summary>
    /// Commands for whoever runs the server, given to the same program as the web server:
    /// <c>dotnet Maentl.WebApi.dll new-firm --name "..." --admin-email ... --admin-name "..." [--partner]</c> and
    /// <c>invite-again --admin-email ...</c>, and <c>after-restore</c>. They do one thing and stop; no web server starts.
    /// </summary>
    public static class FirmCommands
    {
        public const string Usage = """
            Midiora commands:
              new-firm --name "Firm name" --admin-email name@firm.nl --admin-name "First Last" [--partner]
                  Makes a firm and shows the invitation for its first admin.
                  --partner: this admin is also a partner (for a firm of one person).
              invite-again --admin-email name@firm.nl
                  A new invitation for that first admin, while nobody in the firm has set a password.
              after-restore
                  Once, right after a backup was put back and before the web server starts: ends every session, pairing
                  code and Microsoft 365 connection from the backup, and checks and notes the restore in every audit log.
              migrate
                  Brings the database up to date, before a new version of the web server starts. Connects as the owner
                  of the database (ConnectionStrings:MigrationConnection); give the web server itself no such setting.
            """;

        /// <summary>
        /// True when a command was given: a first word that is not a setting. A mistyped command
        /// therefore gets the explanation, and does not start a second web server.
        /// </summary>
        public static bool IsCommand(string[] args) => args.Length > 0 && !args[0].StartsWith('-') && !args[0].StartsWith('/') && !args[0].Contains('=');

        /// <summary>Gives the exit code: 0 done, 1 refused, 2 not understood.</summary>
        public static async Task<int> RunAsync(string[] args, IServiceProvider services, string webApp, TextWriter output)
        {
            var options = Read(args);
            Func<NewFirmService, Task<InvitationResponse>>? work = null;
            object? request = null;
            if (options is not null && args[0] == "new-firm" && Has(options, ["--name", "--admin-email", "--admin-name"], "--partner"))
            {
                var body = new NewFirmRequest
                {
                    FirmName = options["--name"], AdminEmail = options["--admin-email"], AdminName = options["--admin-name"],
                    AdminIsPartner = options.ContainsKey("--partner"),
                };
                (request, work) = (body, s => s.CreateAsync(body));
            }
            else if (options is not null && args[0] == "invite-again" && Has(options, ["--admin-email"]))
            {
                var body = new InviteAgainRequest { AdminEmail = options["--admin-email"] };
                (request, work) = (body, s => s.InviteAgainAsync(body));
            }
            else if (options is { Count: 0 } && args[0] == "after-restore") return await AfterRestoreAsync(services, output);
            if (request is null || work is null)
            {
                await output.WriteLineAsync(Usage);
                return 2;
            }

            // The same rules as at the door of the API. Nothing of what was typed is repeated: it may hold hidden characters.
            var problems = new List<ValidationResult>();
            if (!Validator.TryValidateObject(request, new ValidationContext(request), problems, validateAllProperties: true))
            {
                foreach (var problem in problems) await output.WriteLineAsync($"Not allowed: {string.Join(", ", problem.MemberNames)}. Nothing was changed.");
                return 1;
            }

            using var scope = services.CreateScope();
            InvitationResponse invitation;
            try
            {
                invitation = await work(ActivatorUtilities.CreateInstance<NewFirmService>(scope.ServiceProvider));
            }
            catch (DomainException refused)
            {
                await output.WriteLineAsync($"{refused.Message} Nothing was changed.");
                return 1;
            }

            // As the web app makes it (Maentl.SPA/src/lib/invitation.ts): the key after the # reaches no server and no log.
            await output.WriteLineAsync($"""
                Done. Pass this link on to the first admin, over a channel only they read:

                {webApp}/invitation#{invitation.UserId}.{Uri.EscapeDataString(invitation.Token)}

                It works once, until {invitation.ExpiresAt:yyyy-MM-dd HH:mm} UTC, and is not stored. Lost or too late: invite-again.
                """);
            return 0;
        }

        private static async Task<int> AfterRestoreAsync(IServiceProvider services, TextWriter output)
        {
            var firms = await ActivatorUtilities.CreateInstance<AfterRestoreService>(services).RunAsync();
            foreach (var firm in firms)
                await output.WriteLineAsync($"{(firm.LogIsSound ? "Audit log sound" : "AUDIT LOG WAS CHANGED")}, {firm.LostEvents} known events lost, {firm.MicrosoftConnections} Microsoft 365 connections ended: {firm.Name}");
            await output.WriteLineAsync($"Done for {firms.Count} firms. Everyone signs in again. Tell them what is lost, and that deleted activity, pauses and");
            await output.WriteLineAsync("revoked devices or people from after the backup are back: those have to be done again.");
            return firms.All(f => f.LogIsSound) ? 0 : 1;
        }

        private static bool Has(Dictionary<string, string> options, string[] needed, params string[] optional) =>
            needed.All(options.ContainsKey) && options.Keys.All(k => needed.Contains(k) || optional.Contains(k));

        /// <summary>"--key value" pairs, and --partner by itself. Null when it is anything else, or a key comes twice.</summary>
        private static Dictionary<string, string>? Read(string[] args)
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 1; i < args.Length; i++)
            {
                var key = args[i];
                var value = string.Empty;
                if (key != "--partner")
                {
                    if (!key.StartsWith("--", StringComparison.Ordinal) || ++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal)) return null;
                    value = args[i];
                }
                if (!options.TryAdd(key, value)) return null;
            }
            return options;
        }
    }
}
