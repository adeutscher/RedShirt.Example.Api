using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using System.Net;
using VaultSharp;
using VaultSharp.Core;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Clients;

internal interface IVaultClientWrapper
{
    /// <summary>
    ///     Read the latest version of a KV version 2 secret.
    /// </summary>
    /// <param name="path">Path below the KV mount point, without leading or trailing slashes.</param>
    /// <param name="cancellationToken">
    ///     Stops waiting for the response. VaultSharp has no cancellation support, so the request itself
    ///     still runs until it finishes or reaches its configured timeout.
    /// </param>
    /// <returns>The secret's fields.</returns>
    Task<IDictionary<string, object>> ReadKeyValueV2SecretAsync(string path,
        CancellationToken cancellationToken = default);
}

internal sealed class VaultClientWrapper(
    IVaultClient client,
    IOptions<VaultConfigurationModel> options,
    ILogger<VaultClientWrapper> logger) : IVaultClientWrapper
{
    public async Task<IDictionary<string, object>> ReadKeyValueV2SecretAsync(string path,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await ReadAsync(path, cancellationToken);
        }
        catch (VaultApiException exception) when (exception.HttpStatusCode == HttpStatusCode.Forbidden
                                                  && options.Value.CanReauthenticate)
        {
            /*
             * VaultSharp logs in once and keeps the token. When that token expires, Vault answers 403.
             * Drop the token so the next request logs in again, then try once more. A real permission
             * problem fails the second attempt too, and that failure is the one callers see.
             */
            logger.LogInformation("Vault rejected the current token. Logging in again before retrying.");
            client.V1.Auth.ResetVaultToken();
            return await ReadAsync(path, cancellationToken);
        }
    }

    private async Task<IDictionary<string, object>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var secret = await client.V1.Secrets.KeyValue.V2
            .ReadSecretAsync(path, null, options.Value.EffectiveKeyValueMountPoint, null)
            .WaitAsync(cancellationToken);

        return secret.Data.Data;
    }
}
