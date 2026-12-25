using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RedShirt.Example.Api.HealthChecks;
using System.Text.Json;

namespace RedShirt.Example.Api.Extensions;

/// <summary>
///     Liveness and readiness endpoints for orchestrators and probes. See docs/patterns/hosting.md.
///     <list type="bullet">
///         <item><c>/healthz</c>: liveness. Runs no checks, so it answers 200 while the process serves requests.</item>
///         <item>
///             <c>/readyz</c>: readiness. Runs every check tagged <see cref="ReadyTag" />, and answers 503 when one
///             fails.
///         </item>
///     </list>
///     Both allow anonymous callers and skip rate limiting, so a probe needs no token and cannot be throttled.
/// </summary>
internal static class HealthCheckExtensions
{
    internal const string LivenessPath = "/healthz";
    internal const string ReadinessPath = "/readyz";
    internal const string ReadyTag = "ready";

    /// <summary>A check that takes longer than this is reported as failed.</summary>
    internal static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions ResponseJsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    ///     Registers the health check service and the readiness checks. Add an API's own readiness checks to the returned
    ///     builder with <c>tags: [ReadyTag]</c>.
    /// </summary>
    internal static IHealthChecksBuilder AddApiHealthChecks(this IServiceCollection services)
    {
        return services
            .AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>(DatabaseHealthCheck.Name, tags: [ReadyTag], timeout: CheckTimeout);
    }

    internal static WebApplication MapApiHealthChecks(this WebApplication app)
    {
        app.MapHealthChecks(LivenessPath, new HealthCheckOptions
            {
                Predicate = _ => false,
                ResponseWriter = WriteResponseAsync
            })
            .AllowAnonymous()
            .DisableRateLimiting();

        app.MapHealthChecks(ReadinessPath, new HealthCheckOptions
            {
                Predicate = registration => registration.Tags.Contains(ReadyTag),
                ResponseWriter = WriteResponseAsync
            })
            .AllowAnonymous()
            .DisableRateLimiting();

        return app;
    }

    /// <summary>
    ///     Writes <c>{"status": "...", "checks": {"name": {"status": "...", "description": "..."}}}</c>. Only each
    ///     check's own description is written, never an exception.
    /// </summary>
    internal static Task WriteResponseAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        var body = new HealthResponse(
            report.Status.ToString(),
            report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new HealthCheckEntryResponse(entry.Value.Status.ToString(), entry.Value.Description)));
        return JsonSerializer.SerializeAsync(context.Response.Body, body, ResponseJsonOptions,
            context.RequestAborted);
    }

    internal sealed record HealthResponse(string Status, IReadOnlyDictionary<string, HealthCheckEntryResponse> Checks);

    internal sealed record HealthCheckEntryResponse(string Status, string? Description);
}
