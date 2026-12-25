using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Extensions;
using RedShirt.Example.Api.HealthChecks;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace RedShirt.Example.Api.UnitTests.Tests.Extensions;

public class HealthCheckExtensionsTests
{
    private const string ExtraCheckName = "extra";

    /// <summary>
    ///     Builds an app with the API's health checks, the database check replaced by one with a fixed result, and a
    ///     fallback policy that rejects every anonymous caller, as the template's own fallback does.
    /// </summary>
    private static async Task<HttpResponseMessage> SendAsync(string path, HealthStatus databaseStatus,
        HealthStatus? extraStatus = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services
            .AddAuthentication(RejectingHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, RejectingHandler>(RejectingHandler.SchemeName, null);
        builder.Services.AddAuthorization(options =>
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        var healthChecks = builder.Services.AddApiHealthChecks();
        builder.Services.Configure<HealthCheckServiceOptions>(options =>
        {
            var database = options.Registrations.Single(r => r.Name == DatabaseHealthCheck.Name);
            database.Factory = _ => new FixedHealthCheck(databaseStatus);
        });
        if (extraStatus is { } extra)
        {
            healthChecks.AddCheck(ExtraCheckName, new FixedHealthCheck(extra), tags: [HealthCheckExtensions.ReadyTag]);
        }

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapApiHealthChecks();

        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            using var client = app.GetTestClient();
            return await client.GetAsync(path, TestContext.Current.CancellationToken);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return JsonDocument.Parse(text).RootElement;
    }

    [Theory]
    [InlineData(HealthStatus.Healthy)]
    [InlineData(HealthStatus.Unhealthy)]
    public async Task Liveness_IsAnonymousAndRunsNoChecks(HealthStatus databaseStatus)
    {
        using var response = await SendAsync(HealthCheckExtensions.LivenessPath, databaseStatus);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await BodyAsync(response);
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
        Assert.Empty(body.GetProperty("checks").EnumerateObject());
    }

    [Fact]
    public async Task Readiness_DatabaseAnswers_Ok()
    {
        using var response = await SendAsync(HealthCheckExtensions.ReadinessPath, HealthStatus.Healthy);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await BodyAsync(response);
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
        var database = body.GetProperty("checks").GetProperty(DatabaseHealthCheck.Name);
        Assert.Equal("Healthy", database.GetProperty("status").GetString());
        Assert.Equal(FixedHealthCheck.Description, database.GetProperty("description").GetString());
    }

    [Fact]
    public async Task Readiness_DatabaseFails_ServiceUnavailable()
    {
        using var response = await SendAsync(HealthCheckExtensions.ReadinessPath, HealthStatus.Unhealthy);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await BodyAsync(response);
        Assert.Equal("Unhealthy", body.GetProperty("status").GetString());
        Assert.Equal("Unhealthy",
            body.GetProperty("checks").GetProperty(DatabaseHealthCheck.Name).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Readiness_AnotherReadyCheckFails_ServiceUnavailable()
    {
        using var response = await SendAsync(HealthCheckExtensions.ReadinessPath, HealthStatus.Healthy,
            HealthStatus.Unhealthy);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var checks = (await BodyAsync(response)).GetProperty("checks");
        Assert.Equal("Healthy", checks.GetProperty(DatabaseHealthCheck.Name).GetProperty("status").GetString());
        Assert.Equal("Unhealthy", checks.GetProperty(ExtraCheckName).GetProperty("status").GetString());
    }

    [Fact]
    public void AddApiHealthChecks_RegistersTheDatabaseCheckAsReady()
    {
        var services = new ServiceCollection();
        services.AddApiHealthChecks();
        using var provider = services.BuildServiceProvider();

        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Single(r => r.Name == DatabaseHealthCheck.Name);
        Assert.Contains(HealthCheckExtensions.ReadyTag, registration.Tags);
        Assert.Equal(HealthCheckExtensions.CheckTimeout, registration.Timeout);
    }

    private sealed class FixedHealthCheck(HealthStatus status) : IHealthCheck
    {
        internal const string Description = "fixed";

        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new HealthCheckResult(status, Description));
        }
    }

    /// <summary>Authenticates nobody, so only an anonymous endpoint answers without a 401.</summary>
    private sealed class RejectingHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        internal const string SchemeName = "Rejecting";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }
    }
}
