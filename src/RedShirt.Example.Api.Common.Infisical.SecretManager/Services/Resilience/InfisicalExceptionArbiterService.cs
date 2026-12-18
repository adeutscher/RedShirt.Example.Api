using RedShirt.Example.Api.Common.Infisical.SecretManager.Models;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using System.Net;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.Services.Resilience;

internal interface IInfisicalExceptionArbiterService
{
    InfisicalExceptionArbiterReport GetReport(Exception exception);
}

/// <summary>
///     Classifies Infisical failures by the HTTP status on <see cref="HttpRequestException" />.
///     Unrecognized exception types are marked unexpected so callers surface them raw.
/// </summary>
internal sealed class InfisicalExceptionArbiterService : IInfisicalExceptionArbiterService
{
    private static InfisicalExceptionArbiterReport Fresh(bool isExpected, bool couldBeTransient,
        bool couldBeExternallySolvable)
    {
        return new InfisicalExceptionArbiterReport
        {
            AlreadyHandled = false,
            IsExpected = isExpected,
            CouldBeTransient = couldBeTransient,
            CouldBeExternallySolvable = couldBeExternallySolvable
        };
    }

    private static InfisicalExceptionArbiterReport Handled(bool isExpected, bool couldBeTransient,
        bool couldBeExternallySolvable)
    {
        return new InfisicalExceptionArbiterReport
        {
            AlreadyHandled = true,
            IsExpected = isExpected,
            CouldBeTransient = couldBeTransient,
            CouldBeExternallySolvable = couldBeExternallySolvable
        };
    }

    private static InfisicalExceptionArbiterReport FromStatus(HttpStatusCode? statusCode)
    {
        return (int?) statusCode switch
        {
            // No response at all: connection refused, DNS failure, TLS failure, etc.
            null => Fresh(true, true, true),
            // Malformed request. Fix the key or the configuration.
            (int) HttpStatusCode.BadRequest => Fresh(true, false, false),
            // 401 after a fresh login: the identity or its client secret was revoked.
            // 403: the identity lacks access. 404: the secret, folder or environment is missing.
            // Ops can fix all three in Infisical without restarting the API.
            (int) HttpStatusCode.Unauthorized
                or (int) HttpStatusCode.Forbidden
                or (int) HttpStatusCode.NotFound => Fresh(true, false, true),
            (int) HttpStatusCode.RequestTimeout
                or (int) HttpStatusCode.TooManyRequests => Fresh(true, true, true),
            >= 500 and <= 599 => Fresh(true, true, true),
            // Any other HTTP failure is a request problem that will not fix itself.
            _ => Fresh(true, false, false)
        };
    }

    public InfisicalExceptionArbiterReport GetReport(Exception exception)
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

            HttpRequestException http => FromStatus(http.StatusCode),

            // HttpClient timeout. Caller cancellation never reaches here.
            TimeoutException or TaskCanceledException => Fresh(true, true, true),

            // Unrecognized exception type (including an unreadable response body). Surface it raw.
            _ => Fresh(false, false, false)
        };
    }
}
