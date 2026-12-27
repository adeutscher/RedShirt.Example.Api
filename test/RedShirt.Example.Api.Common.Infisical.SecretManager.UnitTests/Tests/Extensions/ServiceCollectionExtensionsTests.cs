using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.Extensions;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Clients;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Extensions;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Models;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Services;
using RedShirt.Example.Api.Common.SecretManagers.Core.Services;
using ServiceCollectionExtensions =
    RedShirt.Example.Api.Common.Infisical.SecretManager.Extensions.ServiceCollectionExtensions;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.UnitTests.Tests.Extensions;

public class ServiceCollectionExtensionsTests
{
    private const string Section =
        ServiceCollectionExtensions.ConfigurationSectionName;

    private static Dictionary<string, string?> Valid(params (string Key, string? Value)[] overrides)
    {
        var values = new Dictionary<string, string?>
        {
            [$"{Section}:ProjectId"] = "proj",
            [$"{Section}:Environment"] = "dev",
            [$"{Section}:ClientId"] = "id",
            [$"{Section}:ClientSecret"] = "secret"
        };
        foreach (var (key, value) in overrides)
        {
            values[$"{Section}:{key}"] = value;
        }

        return values;
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

        return new ServiceCollection()
            .AddLogging()
            .AddCommonServices()
            .AddSecretManagerInfisical(configuration)
            .BuildServiceProvider();
    }

    [Fact]
    public void HttpClient_UsesSiteUrlAndTimeout()
    {
        using var provider = BuildProvider(Valid(("SiteUrl", "https://infisical.internal"), ("TimeoutSeconds", "9")));

        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(InfisicalApiClient.HttpClientName);

        Assert.Equal(new Uri("https://infisical.internal/"), client.BaseAddress);
        Assert.Equal(TimeSpan.FromSeconds(9), client.Timeout);
    }

    [Theory]
    [InlineData("SiteUrl", "infisical.internal")]
    [InlineData("SiteUrl", "ftp://infisical.internal")]
    [InlineData("SecretPath", "/api/../prod")]
    [InlineData("TimeoutSeconds", "0")]
    public void InvalidValue_FailsValidation(string key, string value)
    {
        using var provider = BuildProvider(Valid((key, value)));

        var thrown = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<InfisicalConfigurationModel>>().Value);
        Assert.Contains(key, thrown.Message);
    }

    [Theory]
    [InlineData("ProjectId")]
    [InlineData("Environment")]
    [InlineData("ClientId")]
    [InlineData("ClientSecret")]
    public void MissingRequiredValue_FailsValidation(string key)
    {
        using var provider = BuildProvider(Valid((key, null)));

        var thrown = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<InfisicalConfigurationModel>>().Value);
        Assert.Contains(key, thrown.Message);
    }

    [Fact]
    public void RegistersSystemTimeProvider_WhenAbsent()
    {
        using var provider = BuildProvider(Valid());

        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void ResolvesSecretManagerWithDefaults()
    {
        using var provider = BuildProvider(Valid());

        Assert.IsType<InfisicalSecretManagerService>(provider.GetRequiredService<ISecretManagerService>());
        var options = provider.GetRequiredService<IOptions<InfisicalConfigurationModel>>().Value;
        Assert.Equal(new Uri("https://app.infisical.com/"), options.EffectiveSiteUri);
        Assert.Equal("/", options.EffectiveSecretPath);
        Assert.True(options.ExpandSecretReferences);
        Assert.True(options.IncludeImports);
    }
}