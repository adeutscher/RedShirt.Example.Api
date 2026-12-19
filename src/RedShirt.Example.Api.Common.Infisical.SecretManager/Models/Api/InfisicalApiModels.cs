using System.Text.Json.Serialization;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.Models.Api;

/// <summary>
///     Body of <c>POST /api/v1/auth/universal-auth/login</c>.
/// </summary>
internal sealed class InfisicalUniversalAuthLoginRequest
{
    [JsonPropertyName("clientId")]
    public required string ClientId { get; init; }

    [JsonPropertyName("clientSecret")]
    public required string ClientSecret { get; init; }
}

/// <summary>
///     Response of <c>POST /api/v1/auth/universal-auth/login</c>.
/// </summary>
internal sealed class InfisicalUniversalAuthLoginResponse
{
    [JsonPropertyName("accessToken")]
    public string? AccessToken { get; init; }

    /// <summary>
    ///     Seconds until the access token expires.
    /// </summary>
    [JsonPropertyName("expiresIn")]
    public double ExpiresIn { get; init; }
}

/// <summary>
///     Response of <c>GET /api/v3/secrets/raw/{secretName}</c>.
/// </summary>
internal sealed class InfisicalGetSecretResponse
{
    [JsonPropertyName("secret")]
    public InfisicalSecret? Secret { get; init; }
}

internal sealed class InfisicalSecret
{
    [JsonPropertyName("secretKey")]
    public string? SecretKey { get; init; }

    [JsonPropertyName("secretValue")]
    public string? SecretValue { get; init; }
}

/// <summary>
///     Error body Infisical returns with non-success responses.
/// </summary>
internal sealed class InfisicalErrorResponse
{
    [JsonPropertyName("message")]
    public string? Message { get; init; }
}