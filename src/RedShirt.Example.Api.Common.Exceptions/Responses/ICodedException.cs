namespace RedShirt.Example.Api.Common.Exceptions.Responses;

/// <summary>
///     A response exception that may carry a machine-readable code. The API exception handler writes a code that is not
///     null as the ProblemDetails extension member <c>code</c>, so a client can tell refusals with the same status apart
///     without reading the detail.
/// </summary>
public interface ICodedException
{
    /// <summary>The code, such as <c>name-taken</c>, or null for none.</summary>
    string? Code { get; }
}
