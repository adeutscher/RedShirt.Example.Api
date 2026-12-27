namespace RedShirt.Example.Api.Common.Exceptions.Responses;

/// <summary>
///     Used within services to abort execution; mapped to an HTTP 400 ProblemDetails response by the API exception
///     handler.
/// </summary>
/// <param name="message">Detail for the response.</param>
/// <param name="code">Optional machine-readable code, written as the ProblemDetails <c>code</c> member.</param>
public class BadRequestException(string message, string? code = null) : Exception(message), ICodedException
{
    public string? Code { get; } = code;
}
