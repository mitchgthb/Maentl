using System.Collections.Concurrent;
using Enums;
using Maentl.Auth;
using Microsoft.AspNetCore.SignalR;

namespace Maentl.Hubs
{
    /// <summary>
    /// Live updates for the web app. Server to browser only: it has no methods a client can call.
    /// Each connection joins its own firm's group and its own user's group, so notifications never
    /// cross firms, and personal ones (your activity changed) reach only that user.
    /// Requires a signed-in, MFA-verified user who does work; device tokens are refused.
    /// </summary>
    [RequirePermission(Permission.OwnWork)]
    public class WorkObserverHub(LiveSessions live, SessionGuard guard) : Hub
    {
        public static string TenantGroup(Guid tenantId) => $"tenant:{tenantId}";

        public static string UserGroup(Guid tenantId, Guid userId) => $"user:{tenantId}:{userId}";

        public override async Task OnConnectedAsync()
        {
            var user = Context.User;
            var tenantId = user?.GetTenantId();
            // A desktop app or extension token is for sending activity, not for watching.
            if (user is null || tenantId is null || user.GetDeviceId() is not null)
            {
                Context.Abort();
                return;
            }

            // Register first, then check once more: a session ended in between is caught either way.
            live.Add(user.GetUserId(), user.GetSessionId(), Context);
            if (!await guard.IsCurrentAsync(user))
            {
                Context.Abort();
                return;
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(tenantId.Value));
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(tenantId.Value, user.GetUserId()));
            await base.OnConnectedAsync();
        }

        public override Task OnDisconnectedAsync(Exception? exception)
        {
            live.Remove(Context);
            return base.OnDisconnectedAsync(exception);
        }
    }

    /// <summary>The open hub connections per person, so that ending someone's sessions closes them too. Per API instance.</summary>
    public sealed class LiveSessions : BL.Access.ILiveSessions
    {
        private readonly ConcurrentDictionary<string, (Guid UserId, Guid? SessionId, HubCallerContext Connection)> _open = new();

        public void Add(Guid userId, Guid? sessionId, HubCallerContext connection) => _open[connection.ConnectionId] = (userId, sessionId, connection);

        public void Remove(HubCallerContext connection) => _open.TryRemove(connection.ConnectionId, out _);

        public void End(Guid userId)
        {
            foreach (var open in _open.Values.Where(o => o.UserId == userId)) open.Connection.Abort();
        }

        /// <summary>Signing out of one browser closes what that browser had open, nothing else.</summary>
        public void EndSession(Guid sessionId)
        {
            foreach (var open in _open.Values.Where(o => o.SessionId == sessionId)) open.Connection.Abort();
        }
    }

    /// <summary>Messages the web app listens for on the hub.</summary>
    public static class WorkEvents
    {
        /// <summary>New captured activity for these days (firm days, yyyy-MM-dd). Carries no content.</summary>
        public const string ActivityChanged = "activityChanged";
    }

    /// <summary>Sends live updates; a failure never fails the request that caused it.</summary>
    public sealed class WorkNotifier(IHubContext<WorkObserverHub> hub, ILogger<WorkNotifier> log)
    {
        public async Task ActivityChangedAsync(Guid tenantId, Guid userId, IEnumerable<DateOnly> days)
        {
            var list = days.Distinct().Order().Select(d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (list.Length == 0) return;
            try
            {
                await hub.Clients.Group(WorkObserverHub.UserGroup(tenantId, userId)).SendAsync(WorkEvents.ActivityChanged, new { days = list });
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Could not send the activity update.");
            }
        }
    }
}
