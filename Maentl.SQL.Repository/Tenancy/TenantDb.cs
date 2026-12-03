using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Maentl.SQL.Repository.Tenancy
{
    /// <summary>Who the current request runs as. Null values mean "nobody" (anonymous, design time).</summary>
    public interface ITenantProvider
    {
        Guid? TenantId { get; }

        Guid? UserId { get; }

        /// <summary>Email of the signed-in user; written to CreatedBy/ModifiedBy and the audit log.</summary>
        string? UserEmail { get; }

        /// <summary>Client IP for the audit log.</summary>
        string? IpAddress { get; }
    }

    /// <summary>
    /// Sets the PostgreSQL session setting <c>app.tenant_id</c> every time EF Core opens a
    /// connection. The row-level security policies read it; without it they return no rows.
    /// </summary>
    public sealed class TenantConnectionInterceptor : DbConnectionInterceptor
    {
        public const string SettingName = "app.tenant_id";

        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            using var command = CreateCommand(connection, eventData);
            command.ExecuteNonQuery();
        }

        public override async Task ConnectionOpenedAsync(
            DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            await using var command = CreateCommand(connection, eventData);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        private static DbCommand CreateCommand(DbConnection connection, ConnectionEndEventData eventData)
        {
            var tenantId = (eventData.Context as MaentlDbContext)?.CurrentTenantId;

            var command = connection.CreateCommand();
            command.CommandText = $"SELECT set_config('{SettingName}', @tenant, false)";
            command.Parameters.Add(new NpgsqlParameter("tenant",
                tenantId is { } id && id != Guid.Empty ? id.ToString() : string.Empty));
            return command;
        }
    }
}
