using Maentl.Auth;
using Microsoft.AspNetCore.SignalR;

namespace Maentl.Hubs
{
    /// <summary>
    /// Each connection joins only its own firm's group, so notifications never cross tenants.
    /// Requires an authenticated, MFA-verified user (fallback policy).
    /// </summary>
    public class WorkObserverHub : Hub
    {
        public static string TenantGroup(Guid tenantId) => $"tenant:{tenantId}";

        public override async Task OnConnectedAsync()
        {
            var tenantId = Context.User?.GetTenantId();
            if (tenantId is null)
            {
                Context.Abort();
                return;
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(tenantId.Value));
            await base.OnConnectedAsync();
        }
    }
}
