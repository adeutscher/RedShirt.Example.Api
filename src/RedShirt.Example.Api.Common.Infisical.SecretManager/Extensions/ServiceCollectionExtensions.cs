using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Clients;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Models;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Services;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Services.Resilience;
using RedShirt.Example.Api.Common.SecretManagers.Core.Services;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.Extensions;

public static class ServiceCollectionExtensions
{
    public const string ConfigurationSectionName = "Common:Secrets:Infisical";

    /// <summary>
    ///     Use Infisical as the secret manager.
    ///     Requires <c>AddCommonServices</c> for <c>ISleepService</c>.
    /// </summary>
    public static IServiceCollection AddSecretManagerInfisical(this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<InfisicalConfigurationModel>()
            .Bind(configuration.GetSection(ConfigurationSectionName))
            .Validate(InfisicalConfigurationModel.HasValidSiteUrl,
                "Infisical SiteUrl must be an absolute http or https URL.")
            .Validate(InfisicalConfigurationModel.HasRequiredValues,
                "Infisical requires ProjectId, Environment, ClientId and ClientSecret.")
            .Validate(InfisicalConfigurationModel.HasValidSecretPath,
                "Infisical SecretPath must be a folder path made of letters, digits, '.', '_' and '-'.")
            .Validate(InfisicalConfigurationModel.HasValidTimeout,
                "Infisical TimeoutSeconds must be greater than zero when set.")
            .ValidateOnStart();

        services
            .AddHttpClient(InfisicalApiClient.HttpClientName)
            .ConfigureHttpClient((sp, client) =>
            {
                var configuration = sp.GetRequiredService<IOptions<InfisicalConfigurationModel>>().Value;
                client.BaseAddress = configuration.EffectiveSiteUri;
                if (configuration.TimeoutSeconds is { } timeoutSeconds)
                {
                    client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
                }
            });

        services.TryAddSingleton(TimeProvider.System);

        return services
            .AddSingleton<IInfisicalApiClient, InfisicalApiClient>()
            .AddSingleton<IInfisicalAccessTokenSource, InfisicalAccessTokenSource>()
            .AddSingleton<IInfisicalExceptionArbiterService, InfisicalExceptionArbiterService>()
            .AddSingleton<IInfisicalRetryWrapperService, InfisicalRetryWrapperService>()
            .AddSingleton<ISecretManagerService, InfisicalSecretManagerService>();
    }
}
