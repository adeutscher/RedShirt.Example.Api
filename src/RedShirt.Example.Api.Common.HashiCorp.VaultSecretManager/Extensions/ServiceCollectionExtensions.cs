using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Clients;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Factories;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Services;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Services.Resilience;
using RedShirt.Example.Api.Common.SecretManagers.Core.Services;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Extensions;

public static class ServiceCollectionExtensions
{
    public const string ConfigurationSectionName = "Common:Secrets:Vault";

    /// <summary>
    ///     Use HashiCorp Vault (KV version 2) as the secret manager.
    ///     Requires <c>AddCommonServices</c> for <c>ISleepService</c>.
    /// </summary>
    public static IServiceCollection AddSecretManagerVault(this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<VaultConfigurationModel>()
            .Bind(configuration.GetSection(ConfigurationSectionName))
            .Validate(VaultConfigurationModel.HasValidAddress,
                "Vault Address must be an absolute http or https URL.")
            .Validate(VaultConfigurationModel.HasCredentialsForAuthMethod,
                "Vault Token auth requires Token. Vault AppRole auth requires AppRoleRoleId.")
            .Validate(VaultConfigurationModel.HasValidTimeout,
                "Vault TimeoutSeconds must be greater than zero when set.")
            .ValidateOnStart();

        return services
            .AddSingleton<IVaultClientFactory, VaultClientFactory>()
            .AddSingleton(sp => sp.GetRequiredService<IVaultClientFactory>().CreateClient())
            .AddSingleton<IVaultClientWrapper, VaultClientWrapper>()
            .AddSingleton<IVaultExceptionArbiterService, VaultExceptionArbiterService>()
            .AddSingleton<IVaultRetryWrapperService, VaultRetryWrapperService>()
            .AddSingleton<ISecretManagerService, VaultSecretManagerService>();
    }
}
