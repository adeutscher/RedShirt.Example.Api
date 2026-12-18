using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Clients;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Models;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Services.Resilience;
using RedShirt.Example.Api.Common.SecretManagers.Core.Services;
using System.Net;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.Services;

/// <summary>
///     Reads secrets from Infisical with a Universal Auth machine identity.
/// </summary>
/// <remarks>
///     Key formats are described on <see cref="InfisicalSecretReference" />.
/// </remarks>
internal sealed class InfisicalSecretManagerService(
    IInfisicalApiClient apiClient,
    IInfisicalAccessTokenSource tokenSource,
    IInfisicalRetryWrapperService retryWrapperService,
    IOptions<InfisicalConfigurationModel> options) : ISecretManagerService
{
    public Task<string> GetSecretAsync(string key, CancellationToken cancellationToken = default)
    {
        var reference = InfisicalSecretReference.Parse(key, options.Value.EffectiveSecretPath);
        return retryWrapperService.RunAsync(ct => FetchAsync(reference, ct), cancellationToken);
    }

    public async Task<Dictionary<string, string>> GetSecretsAsync(List<string> keys,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);

        var baseFolder = options.Value.EffectiveSecretPath;

        // Parse everything first so one bad key fails the call before any request is sent.
        var references = keys
            .Distinct(StringComparer.Ordinal)
            .Select(key => (Key: key, Reference: InfisicalSecretReference.Parse(key, baseFolder)))
            .ToList();

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, reference) in references)
        {
            result[key] = await retryWrapperService.RunAsync(ct => FetchAsync(reference, ct), cancellationToken);
        }

        return result;
    }

    private async Task<string> FetchAsync(InfisicalSecretReference reference, CancellationToken cancellationToken)
    {
        var accessToken = await tokenSource.GetAccessTokenAsync(cancellationToken);
        try
        {
            return await apiClient.GetSecretValueAsync(accessToken, reference, cancellationToken);
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.Unauthorized)
        {
            // The token was revoked or expired early. Log in again and try once more.
            tokenSource.Invalidate(accessToken);
            accessToken = await tokenSource.GetAccessTokenAsync(cancellationToken);
            return await apiClient.GetSecretValueAsync(accessToken, reference, cancellationToken);
        }
    }
}
