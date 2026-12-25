using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RedShirt.Example.Api.DataStores.Common.DapperMySql.Factories;
using RedShirt.Example.Api.DataStores.Constants;
using RedShirt.Example.Api.HealthChecks;
using System.Data;

namespace RedShirt.Example.Api.UnitTests.Tests.HealthChecks;

public class DatabaseHealthCheckTests
{
    private static HealthCheckContext Context(HealthStatus failureStatus = HealthStatus.Unhealthy)
    {
        return new HealthCheckContext
        {
            Registration = new HealthCheckRegistration(DatabaseHealthCheck.Name,
                Mock.Of<IHealthCheck>(), failureStatus, null)
        };
    }

    private static DatabaseHealthCheck Check(ISqlConnectionFactory factory)
    {
        var services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
        return new DatabaseHealthCheck(services, NullLogger<DatabaseHealthCheck>.Instance);
    }

    [Fact]
    public async Task CheckHealthAsync_FactoryCannotBeBuilt_ReportsFailureStatus()
    {
        var services = new ServiceCollection()
            .AddSingleton<ISqlConnectionFactory>(_ => throw new InvalidOperationException("no credentials"))
            .BuildServiceProvider();
        var check = new DatabaseHealthCheck(services, NullLogger<DatabaseHealthCheck>.Instance);

        var result = await check.CheckHealthAsync(Context(), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(DatabaseHealthCheck.UnhealthyDescription, result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_DatabaseAnswers_Healthy()
    {
        var command = new Mock<IDbCommand>();
        command.Setup(c => c.ExecuteScalar()).Returns(1);
        var connection = new Mock<IDbConnection>();
        connection.Setup(c => c.CreateCommand()).Returns(command.Object);
        var factory = new Mock<ISqlConnectionFactory>();
        factory.Setup(f => f.GetMySqlConnectionAsync(DatabaseConstants.PrimaryDatabaseConnectionStringName,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection.Object);

        var check = Check(factory.Object);
        var result = await check.CheckHealthAsync(Context(), TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Healthy, result.Status);
        connection.Verify(c => c.Open(), Times.Once);
        command.VerifySet(c => c.CommandText = "SELECT 1");
        command.Verify(c => c.ExecuteScalar(), Times.Once);
        connection.Verify(c => c.Dispose(), Times.Once);
    }

    [Fact]
    public async Task CheckHealthAsync_ConnectionFails_ReportsFailureStatusWithoutTheExceptionMessage()
    {
        var factory = new Mock<ISqlConnectionFactory>();
        factory.Setup(f => f.GetMySqlConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Server=secret-host;Password=hunter2"));

        var check = Check(factory.Object);
        var result = await check.CheckHealthAsync(Context(HealthStatus.Degraded),
            TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal(DatabaseHealthCheck.UnhealthyDescription, result.Description);
        Assert.Null(result.Exception);
    }

    [Fact]
    public async Task CheckHealthAsync_CallerCancels_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var factory = new Mock<ISqlConnectionFactory>();
        factory.Setup(f => f.GetMySqlConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cancellation.Token));

        var check = Check(factory.Object);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            check.CheckHealthAsync(Context(), cancellation.Token));
    }
}
