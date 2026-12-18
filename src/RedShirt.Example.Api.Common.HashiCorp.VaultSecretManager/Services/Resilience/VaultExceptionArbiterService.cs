using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using System.Net;
using VaultSharp.Core;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Services.Resilience;

internal interface IVaultExceptionArbiterService
{
    VaultExceptionArbiterReport GetReport(Exception exception);
}

/// <summary>
///     Classifies Vault failures, mostly by the HTTP status in <see cref="VaultApiException" />.
///     Unrecognized exception types are marked unexpected so callers surface them raw.
/// </summary>
/// <remarks>
///     Status meanings come from Vault's HTTP API documentation (https://developer.hashicorp.com/vault/api-docs).
/// </remarks>
internal sealed class VaultExceptionArbiterService : IVaultExceptionArbiterService
{
    private static VaultExceptionArbiterReport Fresh(bool isExpected, bool couldBeTransient,
        bool couldBeExternallySolvable)
    {
        return new VaultExceptionArbiterReport
        {
            AlreadyHandled = false,
            IsExpected = isExpected,
            CouldBeTransient = couldBeTransient,
            CouldBeExternallySolvable = couldBeExternallySolvable
        };
    }

    private static VaultExceptionArbiterReport Handled(bool isExpected, bool couldBeTransient,
        bool couldBeExternallySolvable)
    {
        return new VaultExceptionArbiterReport
        {
            AlreadyHandled = true,
            IsExpected = isExpected,
            CouldBeTransient = couldBeTransient,
            CouldBeExternallySolvable = couldBeExternallySolvable
        };
    }

    private static VaultExceptionArbiterReport FromStatus(int statusCode)
    {
        return statusCode switch
        {
            // Malformed request. Fix the key or the configuration.
            (int) HttpStatusCode.BadRequest => Fresh(true, false, false),
            // Missing or forbidden. Ops can write the secret or widen the policy without a restart.
            (int) HttpStatusCode.Unauthorized
                or (int) HttpStatusCode.Forbidden
                or (int) HttpStatusCode.NotFound => Fresh(true, false, true),
            // 412: eventual consistency between nodes. 429: rate limit quota. 473: performance standby.
            (int) HttpStatusCode.PreconditionFailed
                or (int) HttpStatusCode.TooManyRequests
                or 473 => Fresh(true, true, true),
            // 500: internal error. 502: upstream failure. 503: sealed or in maintenance. 504: timeout.
            >= 500 and <= 599 => Fresh(true, true, true),
            // Any other HTTP failure is a request problem that will not fix itself.
            >= 400 and <= 499 => Fresh(true, false, false),
            // VaultSharp also raises VaultApiException without an HTTP status. Surface those raw.
            _ => Fresh(false, false, false)
        };
    }

    public VaultExceptionArbiterReport GetReport(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        while (exception is AggregateException {InnerExceptions.Count: 1, InnerException: not null} aggregate)
        {
            exception = aggregate.InnerException!;
        }

        return exception switch
        {
            // Already classified/wrapped by an earlier secret-manager layer. Do not wrap again.
            // Only allow further retry when the prior wrapper has not already exhausted retries.
            ApiSecretManagerException secretManager =>
                Handled(
                    true,
                    secretManager is {IsHandled: false, CouldBeTransient: true},
                    secretManager.CouldBeExternallySolvable),

            VaultApiException vault => FromStatus(vault.StatusCode),

            // Connection refused, DNS failure, TLS failure, etc. The server or network may recover.
            HttpRequestException => Fresh(true, true, true),

            // HttpClient timeout (VaultServiceTimeout). Caller cancellation never reaches here.
            TimeoutException or TaskCanceledException => Fresh(true, true, true),

            // Unrecognized exception type. Unexpected so callers surface the raw failure.
            _ => Fresh(false, false, false)
        };
    }
}
