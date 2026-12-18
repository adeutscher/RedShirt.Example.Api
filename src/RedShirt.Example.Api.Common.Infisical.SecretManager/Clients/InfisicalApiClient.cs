using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Models;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Models.Api;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.Clients;

internal interface IInfisicalApiClient
{
    /// <summary>
    ///     Log in with Universal Auth.
    /// </summary>
    /// <exception cref="HttpRequestException">
    ///     Non-success response, with <see cref="HttpRequestException.StatusCode" /> set, or a network failure.
    /// </exception>
    Task<InfisicalUniversalAuthLoginResponse> LoginAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Read one secret's value.
    /// </summary>
    /// <exception cref="HttpRequestException">
    ///     Non-success response, with <see cref="HttpRequestException.StatusCode" /> set, or a network failure.
    /// </exception>
    Task<string> GetSecretValueAsync(string accessToken, InfisicalSecretReference reference,
        CancellationToken cancellationToken = default);
}

/// <summary>
///     Minimal client for the Infisical REST API (https://infisical.com/docs/api-reference).
/// </summary>
/// <remarks>
///     The official Infisical .NET SDK is not used. It retries every non-success response, 404 and 403 included,
///     with up to 14 seconds of backoff, drops the HTTP status from its exceptions, and has no cancellation
///     support. Those clash with the classification and retry handling every secret manager here relies on.
/// </remarks>
internal sealed class InfisicalApiClient : IInfisicalApiClient
{
    public const string HttpClientName = "Infisical";

    /// <summary>
    ///     Longest Infisical error message copied into exception messages.
    /// </summary>
    private const int MaxErrorDetailLength = 256;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<InfisicalConfigurationModel> _options;

    public InfisicalApiClient(IHttpClientFactory httpClientFactory,
        IOptions<InfisicalConfigurationModel> options,
        ILogger<InfisicalApiClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;

        if (options.Value.EffectiveSiteUri.Scheme == Uri.UriSchemeHttp)
        {
            logger.LogWarning(
                "Infisical site URL {SiteUrl} does not use HTTPS. Client secrets, tokens and secrets are sent in " +
                "plain text. Only use this against a local development instance.",
                options.Value.EffectiveSiteUri);
        }
    }

    public async Task<InfisicalUniversalAuthLoginResponse> LoginAsync(CancellationToken cancellationToken = default)
    {
        var configuration = _options.Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/universal-auth/login");
        request.Content = JsonContent.Create(new InfisicalUniversalAuthLoginRequest
        {
            ClientId = configuration.ClientId ?? string.Empty,
            ClientSecret = configuration.ClientSecret ?? string.Empty
        });

        using var response = await CreateClient().SendAsync(request, cancellationToken);
        await ThrowIfFailedAsync(response, "login", cancellationToken);

        var body = await response.Content.ReadFromJsonAsync<InfisicalUniversalAuthLoginResponse>(cancellationToken);
        if (string.IsNullOrEmpty(body?.AccessToken))
        {
            throw new JsonException("Infisical login response had no access token.");
        }

        return body;
    }

    public async Task<string> GetSecretValueAsync(string accessToken, InfisicalSecretReference reference,
        CancellationToken cancellationToken = default)
    {
        var configuration = _options.Value;
        var query = string.Join('&',
            Pair("workspaceId", configuration.ProjectId),
            Pair("environment", configuration.Environment),
            Pair("secretPath", reference.Folder),
            Pair("expandSecretReferences", configuration.ExpandSecretReferences ? "true" : "false"),
            Pair("include_imports", configuration.IncludeImports ? "true" : "false"));

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"api/v3/secrets/raw/{Uri.EscapeDataString(reference.Name)}?{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await CreateClient().SendAsync(request, cancellationToken);
        await ThrowIfFailedAsync(response, $"read of secret '{reference.Name}' in '{reference.Folder}'",
            cancellationToken);

        var body = await response.Content.ReadFromJsonAsync<InfisicalGetSecretResponse>(cancellationToken);
        return body?.Secret?.SecretValue
               ?? throw new JsonException("Infisical secret response had no secret value.");
    }

    private HttpClient CreateClient()
    {
        return _httpClientFactory.CreateClient(HttpClientName);
    }

    private static string Pair(string name, string? value)
    {
        return $"{name}={Uri.EscapeDataString(value ?? string.Empty)}";
    }

    /// <summary>
    ///     Throw <see cref="HttpRequestException" /> with the status code for a non-success response.
    ///     The request body (which can hold the client secret) is never part of the message.
    /// </summary>
    private static async Task ThrowIfFailedAsync(HttpResponseMessage response, string operation,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        string? detail = null;
        try
        {
            var error = await response.Content.ReadFromJsonAsync<InfisicalErrorResponse>(cancellationToken);
            detail = error?.Message;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            // Not a JSON error body (a proxy's HTML page, for example). The status code is enough.
        }

        if (detail is {Length: > MaxErrorDetailLength})
        {
            detail = detail[..MaxErrorDetailLength];
        }

        var status = (int) response.StatusCode;
        var message = string.IsNullOrWhiteSpace(detail)
            ? $"Infisical {operation} failed with HTTP {status} ({response.StatusCode})."
            : $"Infisical {operation} failed with HTTP {status} ({response.StatusCode}): {detail}";

        throw new HttpRequestException(message, null, response.StatusCode);
    }
}
