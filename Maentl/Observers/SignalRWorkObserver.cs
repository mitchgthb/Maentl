using BL.Observers;
using Maentl.Hubs;
using Maentl.SQL.Repository.Tenancy;
using Microsoft.AspNetCore.SignalR;

namespace Maentl.WebApi.Observers
{
    /// <summary>Sends work notifications to the current firm's group only, never to all clients.</summary>
    public class SignalRWorkObserver : IWorkObserver
    {
        private readonly IHubContext<WorkObserverHub> _hubContext;
        private readonly ITenantProvider _tenant;

        public SignalRWorkObserver(IHubContext<WorkObserverHub> hubContext, ITenantProvider tenant)
        {
            _hubContext = hubContext;
            _tenant = tenant;
        }

        public Task NotifyWorkCreatedAsync(int workEntryId) => SendAsync("WorkCreated", workEntryId);

        public Task NotifyWorkApprovedAsync(int workEntryId) => SendAsync("WorkApproved", workEntryId);

        public Task NotifyWorkDeletedAsync(int workEntryId) => SendAsync("WorkDeleted", workEntryId);

        private Task SendAsync(string method, int workEntryId) =>
            _tenant.TenantId is { } tenantId
                ? _hubContext.Clients.Group(WorkObserverHub.TenantGroup(tenantId)).SendAsync(method, workEntryId)
                : Task.CompletedTask;
    }
}
