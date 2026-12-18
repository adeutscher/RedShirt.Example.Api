using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using VaultSharp;
using VaultSharp.V1.AuthMethods;
using VaultSharp.V1.AuthMethods.AppRole;
using VaultSharp.V1.AuthMethods.Token;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Factories;

internal interface IVaultClientFactory
{
    IVaultClient CreateClient();
}

/// <summary>
///     Builds the VaultSharp client from <see cref="VaultConfigurationModel" />.
/// </summary>
/// <remarks>
///     To add another auth method (Kubernetes, for example), add a <see cref="VaultAuthMethod" /> member and a
///     matching arm in <see cref="CreateAuthMethodInfo" />. See <c>docs/patterns/secret-manager.md</c>.
/// </remarks>
internal sealed class VaultClientFactory(
    IOptions<VaultConfigurationModel> options,
    ILogger<VaultClientFactory> logger) : IVaultClientFactory
{
    public IVaultClient CreateClient()
    {
        var configuration = options.Value;

        if (Uri.TryCreate(configuration.Address, UriKind.Absolute, out var address)
            && address.Scheme == Uri.UriSchemeHttp)
        {
            logger.LogWarning(
                "Vault address {VaultAddress} does not use HTTPS. Tokens and secrets are sent in plain text. " +
                "Only use this against a local development server.",
                configuration.Address);
        }

        var settings = new VaultClientSettings(configuration.Address, CreateAuthMethodInfo(configuration))
        {
            Namespace = string.IsNullOrWhiteSpace(configuration.Namespace) ? null : configuration.Namespace
        };

        if (configuration.TimeoutSeconds is { } timeoutSeconds)
        {
            settings.VaultServiceTimeout = TimeSpan.FromSeconds(timeoutSeconds);
        }

        return new VaultClient(settings);
    }

    internal static IAuthMethodInfo CreateAuthMethodInfo(VaultConfigurationModel configuration)
    {
        return configuration.AuthMethod switch
        {
            VaultAuthMethod.Token => new TokenAuthMethodInfo(configuration.Token),
            VaultAuthMethod.AppRole => new AppRoleAuthMethodInfo(
                configuration.EffectiveAppRoleMountPoint,
                configuration.AppRoleRoleId,
                string.IsNullOrWhiteSpace(configuration.AppRoleSecretId) ? null : configuration.AppRoleSecretId),
            _ => throw new InvalidOperationException(
                $"Unsupported Vault auth method: {configuration.AuthMethod}")
        };
    }
}
