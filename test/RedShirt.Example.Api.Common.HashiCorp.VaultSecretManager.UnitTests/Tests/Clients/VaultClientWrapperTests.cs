using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Clients;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using System.Net;
using VaultSharp;
using VaultSharp.Core;
using VaultSharp.V1.Commons;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.UnitTests.Tests.Clients;

public class VaultClientWrapperTests
{
    private static Secret<SecretData> SecretWith(string field, object value)
    {
        return new Secret<SecretData>
        {
            Data = new SecretData {Data = new Dictionary<string, object> {[field] = value}}
        };
    }

    private static VaultClientWrapper CreateWrapper(Mock<IVaultClient> client, VaultAuthMethod authMethod,
        string? mountPoint = null)
    {
        return new VaultClientWrapper(
            client.Object,
            Options.Create(new VaultConfigurationModel
            {
                Address = "https://vault",
                AuthMethod = authMethod,
                KeyValueMountPoint = mountPoint
            }),
            NullLogger<VaultClientWrapper>.Instance);
    }

    [Fact]
    public async Task ReadsFromConfiguredMountPoint()
    {
        var client = new Mock<IVaultClient> {DefaultValue = DefaultValue.Mock};
        client.Setup(c => c.V1.Secrets.KeyValue.V2.ReadSecretAsync("app/db", null, "kv", null))
            .ReturnsAsync(SecretWith("password", "p"));

        var result = await CreateWrapper(client, VaultAuthMethod.Token, "/kv/")
            .ReadKeyValueV2SecretAsync("app/db", TestContext.Current.CancellationToken);

        Assert.Equal("p", result["password"]);
    }

    [Fact]
    public async Task DefaultsToSecretMountPoint()
    {
        var client = new Mock<IVaultClient> {DefaultValue = DefaultValue.Mock};
        client.Setup(c => c.V1.Secrets.KeyValue.V2.ReadSecretAsync("a", null, "secret", null))
            .ReturnsAsync(SecretWith("value", "v"));

        var result = await CreateWrapper(client, VaultAuthMethod.Token)
            .ReadKeyValueV2SecretAsync("a", TestContext.Current.CancellationToken);

        Assert.Equal("v", result["value"]);
    }

    [Fact]
    public async Task AppRole_Forbidden_ResetsTokenAndRetriesOnce()
    {
        var client = new Mock<IVaultClient> {DefaultValue = DefaultValue.Mock};
        client.SetupSequence(c => c.V1.Secrets.KeyValue.V2.ReadSecretAsync("a", null, "secret", null))
            .ThrowsAsync(new VaultApiException(HttpStatusCode.Forbidden, "permission denied"))
            .ReturnsAsync(SecretWith("value", "v"));

        var result = await CreateWrapper(client, VaultAuthMethod.AppRole)
            .ReadKeyValueV2SecretAsync("a", TestContext.Current.CancellationToken);

        Assert.Equal("v", result["value"]);
        client.Verify(c => c.V1.Auth.ResetVaultToken(), Times.Once);
        client.Verify(c => c.V1.Secrets.KeyValue.V2.ReadSecretAsync("a", null, "secret", null), Times.Exactly(2));
    }

    [Fact]
    public async Task AppRole_ForbiddenTwice_Throws()
    {
        var client = new Mock<IVaultClient> {DefaultValue = DefaultValue.Mock};
        client.Setup(c => c.V1.Secrets.KeyValue.V2.ReadSecretAsync("a", null, "secret", null))
            .ThrowsAsync(new VaultApiException(HttpStatusCode.Forbidden, "permission denied"));

        var thrown = await Assert.ThrowsAsync<VaultApiException>(() => CreateWrapper(client, VaultAuthMethod.AppRole)
            .ReadKeyValueV2SecretAsync("a", TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Forbidden, thrown.HttpStatusCode);
        client.Verify(c => c.V1.Auth.ResetVaultToken(), Times.Once);
    }

    [Fact]
    public async Task Token_Forbidden_DoesNotReauthenticate()
    {
        var client = new Mock<IVaultClient> {DefaultValue = DefaultValue.Mock};
        client.Setup(c => c.V1.Secrets.KeyValue.V2.ReadSecretAsync("a", null, "secret", null))
            .ThrowsAsync(new VaultApiException(HttpStatusCode.Forbidden, "permission denied"));

        await Assert.ThrowsAsync<VaultApiException>(() => CreateWrapper(client, VaultAuthMethod.Token)
            .ReadKeyValueV2SecretAsync("a", TestContext.Current.CancellationToken));

        client.Verify(c => c.V1.Auth.ResetVaultToken(), Times.Never);
        client.Verify(c => c.V1.Secrets.KeyValue.V2.ReadSecretAsync("a", null, "secret", null), Times.Once);
    }

    [Fact]
    public async Task AppRole_NotFound_DoesNotReauthenticate()
    {
        var client = new Mock<IVaultClient> {DefaultValue = DefaultValue.Mock};
        client.Setup(c => c.V1.Secrets.KeyValue.V2.ReadSecretAsync("a", null, "secret", null))
            .ThrowsAsync(new VaultApiException(HttpStatusCode.NotFound, "not found"));

        await Assert.ThrowsAsync<VaultApiException>(() => CreateWrapper(client, VaultAuthMethod.AppRole)
            .ReadKeyValueV2SecretAsync("a", TestContext.Current.CancellationToken));

        client.Verify(c => c.V1.Auth.ResetVaultToken(), Times.Never);
    }

    [Fact]
    public async Task CancelledToken_StopsWaiting()
    {
        var never = new TaskCompletionSource<Secret<SecretData>>();
        var client = new Mock<IVaultClient> {DefaultValue = DefaultValue.Mock};
        client.Setup(c => c.V1.Secrets.KeyValue.V2.ReadSecretAsync("a", null, "secret", null))
            .Returns(never.Task);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateWrapper(client, VaultAuthMethod.Token)
            .ReadKeyValueV2SecretAsync("a", cts.Token));
    }
}
