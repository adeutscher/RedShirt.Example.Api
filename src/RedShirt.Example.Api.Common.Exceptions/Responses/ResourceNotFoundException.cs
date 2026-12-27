namespace RedShirt.Example.Api.Common.Exceptions.Responses;

/// <summary>
///     Used within services to abort execution; mapped to an HTTP 404 ProblemDetails response by the API exception
///     handler.
/// </summary>
/// <param name="message">
///     Optional detail for the response, such as which record was missing. Without one, the response has no detail.
/// </param>
public class ResourceNotFoundException(string? message = null) : Exception(message ?? string.Empty);
