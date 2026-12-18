using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Clients;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Services.Resilience;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using RedShirt.Example.Api.Common.SecretManagers.Core.Services;
using System.Globalization;
using System.Text.Json;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Services;

/// <summary>
///     Reads secrets from a HashiCorp Vault KV version 2 secrets engine.
/// </summary>
/// <remarks>
///     Keys use the form <c>path/to/secret#field</c>. See <see cref="VaultSecretReference" />.
/// </remarks>
internal sealed class VaultSecretManagerService(
    IVaultClientWrapper client,
    IVaultRetryWrapperService retryWrapperService,
    IOptions<VaultConfigurationModel> options) : ISecretManagerService
{
    public async Task<string> GetSecretAsync(string key, CancellationToken cancellationToken = default)
    {
        var reference = VaultSecretReference.Parse(key, options.Value.EffectiveDefaultField);
        var data = await retryWrapperService.RunAsync(
            ct => client.ReadKeyValueV2SecretAsync(reference.Path, ct), cancellationToken);
        return ExtractField(reference, data);
    }

    public async Task<Dictionary<string, string>> GetSecretsAsync(List<string> keys,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);

        var defaultField = options.Value.EffectiveDefaultField;

        // Parse everything first so one bad key fails the call before any request is sent.
        var references = keys
            .Distinct(StringComparer.Ordinal)
            .Select(key => (Key: key, Reference: VaultSecretReference.Parse(key, defaultField)))
            .ToList();

        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        // Several keys can name fields of the same secret. Read each secret once.
        foreach (var group in references.GroupBy(r => r.Reference.Path, StringComparer.Ordinal))
        {
            var path = group.Key;
            var data = await retryWrapperService.RunAsync(
                ct => client.ReadKeyValueV2SecretAsync(path, ct), cancellationToken);

            foreach (var (key, reference) in group)
            {
                result[key] = ExtractField(reference, data);
            }
        }

        return result;
    }

    private static string ExtractField(VaultSecretReference reference, IDictionary<string, object> data)
    {
        if (!data.TryGetValue(reference.Field, out var value) || value is null)
        {
            throw new ApiSecretManagerException(
                $"Vault secret '{reference.Path}' has no field '{reference.Field}'")
            {
                CouldBeTransient = false,
                IsHandled = false,
                CouldBeExternallySolvable = true
            };
        }

        return value switch
        {
            string text => text,
            JsonElement {ValueKind: JsonValueKind.String} element => element.GetString()!,
            JsonElement {ValueKind: JsonValueKind.Null} => throw new ApiSecretManagerException(
                $"Vault secret '{reference.Path}' has a null field '{reference.Field}'")
            {
                CouldBeTransient = false,
                IsHandled = false,
                CouldBeExternallySolvable = true
            },
            // Numbers, booleans, objects and arrays come back as their JSON text.
            JsonElement element => element.GetRawText(),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }
}
