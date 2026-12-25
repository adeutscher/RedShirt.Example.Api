using Microsoft.Extensions.Diagnostics.HealthChecks;
using RedShirt.Example.Api.DataStores.Common.DapperMySql.Factories;
using RedShirt.Example.Api.DataStores.Constants;
using System.Data;
using System.Data.Common;

namespace RedShirt.Example.Api.HealthChecks;

/// <summary>
///     Readiness check: opens a connection to the primary database and runs <c>SELECT 1</c>.
///     <para>
///         The failure description is fixed text. The exception is logged, not returned, so a probe never sees a host
///         name, user name, or driver message.
///     </para>
///     <para>
///         The connection factory is resolved inside the check, not injected. Its dependencies include the secret
///         manager, whose client can throw while it is built (for example, no cloud credentials). The health check
///         service builds a check outside its own error handling, so an injected factory would turn that into a 500
///         rather than an unhealthy report.
///     </para>
/// </summary>
internal class DatabaseHealthCheck(
    IServiceProvider serviceProvider,
    ILogger<DatabaseHealthCheck> logger) : IHealthCheck
{
    internal const string Name = "database";
    internal const string HealthyDescription = "The primary database answered.";
    internal const string UnhealthyDescription = "The primary database did not answer.";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var sqlConnectionFactory = serviceProvider.GetRequiredService<ISqlConnectionFactory>();
            using var connection = await sqlConnectionFactory.GetMySqlConnectionAsync(
                DatabaseConstants.PrimaryDatabaseConnectionStringName, cancellationToken);
            await OpenAsync(connection, cancellationToken);

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            if (command is DbCommand dbCommand)
            {
                await dbCommand.ExecuteScalarAsync(cancellationToken);
            }
            else
            {
                command.ExecuteScalar();
            }

            return HealthCheckResult.Healthy(HealthyDescription);
        }
        catch (Exception exception) when (exception is not OperationCanceledException ||
                                          !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Readiness check {CheckName} failed.", Name);
            return new HealthCheckResult(context.Registration.FailureStatus, UnhealthyDescription);
        }
    }

    private static Task OpenAsync(IDbConnection connection, CancellationToken cancellationToken)
    {
        if (connection is DbConnection dbConnection)
        {
            return dbConnection.OpenAsync(cancellationToken);
        }

        connection.Open();
        return Task.CompletedTask;
    }
}
