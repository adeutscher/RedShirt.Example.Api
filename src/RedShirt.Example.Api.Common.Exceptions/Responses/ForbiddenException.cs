namespace RedShirt.Example.Api.Common.Exceptions.Responses;

/// <summary>
///     Used within services when the caller may not act on this resource, for a reason that authorization policies
///     cannot see (for example a rule that depends on the resource's current state); mapped to an HTTP 403
///     ProblemDetails response by the API exception handler. The message says why.
/// </summary>
/// <param name="message">Detail for the response.</param>
public class ForbiddenException(string message) : Exception(message);
