namespace RedShirt.Example.Api.Common.Exceptions.Responses;

/// <summary>
///     Used within services when the resource is locked against changes (for example while it is being published);
///     mapped to an HTTP 423 ProblemDetails response by the API exception handler.
/// </summary>
/// <param name="message">Detail for the response.</param>
public class LockedException(string message) : Exception(message);
