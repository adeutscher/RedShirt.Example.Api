using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Factories;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using VaultSharp.V1.AuthMethods.AppRole;
using VaultSharp.V1.AuthMethods.Token;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.UnitTests.Tests.Factories;

public class VaultClientFactoryTests
{
    [Fact]
    public void AppRole_CreatesAppRoleAuthWithDefaultMount()
    {
        var auth = VaultClientFactory.CreateAuthMethodInfo(new VaultConfigurationModel
        {
            AuthMethod = VaultAuthMethod.AppRole,
            AppRoleRoleId = "role",
            AppRoleSecretId = "secret"
        });

        var appRole = Assert.IsType<AppRoleAuthMethodInfo>(auth);
        Assert.Equal("approle", appRole.MountPoint);
        Assert.Equal("role", appRole.RoleId);
        Assert.Equal("secret", appRole.SecretId);
    }

    [Fact]
    public void AppRole_CustomMountAndNoSecretId()
    {
        var auth = VaultClientFactory.CreateAuthMethodInfo(new VaultConfigurationModel
        {
            AuthMethod = VaultAuthMethod.AppRole,
            AppRoleRoleId = "role",
            AppRoleSecretId = " ",
            AppRoleMountPoint = "/team-approle/"
        });

        var appRole = Assert.IsType<AppRoleAuthMethodInfo>(auth);
        Assert.Equal("team-approle", appRole.MountPoint);
        Assert.Null(appRole.SecretId);
    }

    [Fact]
    public void CreateClient_AppliesSettings()
    {
        var factory = new VaultClientFactory(
            Options.Create(new VaultConfigurationModel
            {
                Address = "https://vault.example.com:8200",
                Namespace = "team",
                Token = "t",
                TimeoutSeconds = 7
            }),
            NullLogger<VaultClientFactory>.Instance);

        var client = factory.CreateClient();

        Assert.Equal("https://vault.example.com:8200", client.Settings.VaultServerUriWithPort);
        Assert.Equal("team", client.Settings.Namespace);
        Assert.Equal(TimeSpan.FromSeconds(7), client.Settings.VaultServiceTimeout);
    }

    [Fact]
    public void CreateClient_BlankNamespace_IsNull()
    {
        var factory = new VaultClientFactory(
            Options.Create(new VaultConfigurationModel
                {Address = "http://localhost:8200", Namespace = "", Token = "t"}),
            NullLogger<VaultClientFactory>.Instance);

        var client = factory.CreateClient();

        Assert.Null(client.Settings.Namespace);
        Assert.Null(client.Settings.VaultServiceTimeout);
    }

    [Fact]
    public void Token_CreatesTokenAuth()
    {
        var auth = VaultClientFactory.CreateAuthMethodInfo(new VaultConfigurationModel
        {
            AuthMethod = VaultAuthMethod.Token,
            Token = "t"
        });

        var token = Assert.IsType<TokenAuthMethodInfo>(auth);
        Assert.Equal("t", token.VaultToken);
    }
}