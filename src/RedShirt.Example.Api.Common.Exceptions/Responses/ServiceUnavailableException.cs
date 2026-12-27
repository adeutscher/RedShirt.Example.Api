namespace RedShirt.Example.Api.Common.Exceptions.Responses;

/// <summary>
///     Used within services when a dependency the operation needs is briefly unavailable, such as a distributed lock
///     that could not be taken in time; mapped to an HTTP 503 ProblemDetails response by the API exception handler.
/// </summary>
/// <param name="message">Detail for the response.</param>
/// <param name="code">Optional machine-readable code, written as the ProblemDetails <c>code</c> member.</param>
public class ServiceUnavailableException(string message, string? code = null) : Exception(message), ICodedException
{
    public string? Code { get; } = code;
}
