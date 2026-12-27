using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.Extensions;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Extensions;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Services;
using RedShirt.Example.Api.Common.SecretManagers.Core.Services;
using ServiceCollectionExtensions =
    RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Extensions.ServiceCollectionExtensions;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.UnitTests.Tests.Extensions;

public class ServiceCollectionExtensionsTests
{
    private const string Section =
        ServiceCollectionExtensions.ConfigurationSectionName;

    private static ServiceProvider BuildProvider(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

        return new ServiceCollection()
            .AddLogging()
            .AddCommonServices()
            .AddSecretManagerVault(configuration)
            .BuildServiceProvider();
    }

    [Fact]
    public void AppRole_BindsSettings()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{Section}:Address"] = "https://vault.example.com:8200",
            [$"{Section}:AuthMethod"] = "AppRole",
            [$"{Section}:AppRoleRoleId"] = "role",
            [$"{Section}:AppRoleSecretId"] = "secret",
            [$"{Section}:KeyValueMountPoint"] = "kv",
            [$"{Section}:DefaultField"] = "data"
        });

        var options = provider.GetRequiredService<IOptions<VaultConfigurationModel>>().Value;
        Assert.Equal(VaultAuthMethod.AppRole, options.AuthMethod);
        Assert.Equal("kv", options.EffectiveKeyValueMountPoint);
        Assert.Equal("data", options.EffectiveDefaultField);
        Assert.IsType<VaultSecretManagerService>(provider.GetRequiredService<ISecretManagerService>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("vault.example.com")]
    [InlineData("ftp://vault.example.com")]
    public void InvalidAddress_FailsValidation(string? address)
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{Section}:Address"] = address,
            [$"{Section}:Token"] = "t"
        });

        var thrown = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<VaultConfigurationModel>>().Value);
        Assert.Contains("Address", thrown.Message);
    }

    [Theory]
    [InlineData("Token")]
    [InlineData("AppRole")]
    public void MissingCredentials_FailsValidation(string authMethod)
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{Section}:Address"] = "https://vault.example.com:8200",
            [$"{Section}:AuthMethod"] = authMethod
        });

        var thrown = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<VaultConfigurationModel>>().Value);
        Assert.Contains(authMethod, thrown.Message);
    }

    [Fact]
    public void NonPositiveTimeout_FailsValidation()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{Section}:Address"] = "https://vault.example.com:8200",
            [$"{Section}:Token"] = "t",
            [$"{Section}:TimeoutSeconds"] = "0"
        });

        var thrown = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<VaultConfigurationModel>>().Value);
        Assert.Contains("TimeoutSeconds", thrown.Message);
    }

    [Fact]
    public void Token_ResolvesSecretManager()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            [$"{Section}:Address"] = "https://vault.example.com:8200",
            [$"{Section}:Token"] = "t"
        });

        Assert.IsType<VaultSecretManagerService>(provider.GetRequiredService<ISecretManagerService>());
    }
}