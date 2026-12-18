using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Clients;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Services;
using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Services.Resilience;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using System.Text.Json;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.UnitTests.Tests.Services;

public class VaultSecretManagerServiceTests
{
    private sealed class PassthroughRetryWrapper : IVaultRetryWrapperService
    {
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> func, CancellationToken cancellationToken = default)
        {
            return func(cancellationToken);
        }
    }

    private static VaultSecretManagerService CreateService(Mock<IVaultClientWrapper> client,
        string? defaultField = null)
    {
        return new VaultSecretManagerService(
            client.Object,
            new PassthroughRetryWrapper(),
            Options.Create(new VaultConfigurationModel {Address = "https://vault", DefaultField = defaultField}));
    }

    private static JsonElement Json(string json)
    {
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    public class GetSecretAsync
    {
        [Fact]
        public async Task ReturnsNamedField()
        {
            var value = Guid.NewGuid().ToString("N");
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);
            client.Setup(c => c.ReadKeyValueV2SecretAsync("app/db", TestContext.Current.CancellationToken))
                .ReturnsAsync(new Dictionary<string, object> {["password"] = Json($"\"{value}\"")});

            var result = await CreateService(client)
                .GetSecretAsync("app/db#password", TestContext.Current.CancellationToken);

            Assert.Equal(value, result);
            client.VerifyAll();
        }

        [Fact]
        public async Task NoField_ReadsConfiguredDefaultField()
        {
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);
            client.Setup(c => c.ReadKeyValueV2SecretAsync("redis/connection-string", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<string, object> {["conn"] = "redis:6379"});

            var result = await CreateService(client, "conn")
                .GetSecretAsync("/redis/connection-string", TestContext.Current.CancellationToken);

            Assert.Equal("redis:6379", result);
        }

        [Theory]
        [InlineData("42", "42")]
        [InlineData("true", "true")]
        [InlineData("{\"a\":1}", "{\"a\":1}")]
        public async Task NonStringJson_ReturnsRawJson(string json, string expected)
        {
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);
            client.Setup(c => c.ReadKeyValueV2SecretAsync("a", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<string, object> {["value"] = Json(json)});

            var result = await CreateService(client).GetSecretAsync("a", TestContext.Current.CancellationToken);

            Assert.Equal(expected, result);
        }

        [Fact]
        public async Task MissingField_ThrowsExternallySolvable()
        {
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);
            client.Setup(c => c.ReadKeyValueV2SecretAsync("a", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<string, object> {["other"] = "x"});

            var thrown = await Assert.ThrowsAsync<ApiSecretManagerException>(() =>
                CreateService(client).GetSecretAsync("a#missing", TestContext.Current.CancellationToken));

            Assert.True(thrown.CouldBeExternallySolvable);
            Assert.False(thrown.CouldBeTransient);
            Assert.Contains("missing", thrown.Message);
        }

        [Fact]
        public async Task NullJsonField_ThrowsExternallySolvable()
        {
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);
            client.Setup(c => c.ReadKeyValueV2SecretAsync("a", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<string, object> {["value"] = Json("null")});

            var thrown = await Assert.ThrowsAsync<ApiSecretManagerException>(() =>
                CreateService(client).GetSecretAsync("a", TestContext.Current.CancellationToken));

            Assert.True(thrown.CouldBeExternallySolvable);
        }

        [Fact]
        public async Task InvalidKey_DoesNotCallVault()
        {
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);

            await Assert.ThrowsAsync<ApiSecretManagerException>(() =>
                CreateService(client).GetSecretAsync("../etc", TestContext.Current.CancellationToken));

            client.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task PropagatesClientException()
        {
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);
            client.Setup(c => c.ReadKeyValueV2SecretAsync("a", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("boom"));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CreateService(client).GetSecretAsync("a", TestContext.Current.CancellationToken));
        }
    }

    public class GetSecretsAsync
    {
        [Fact]
        public async Task ReadsEachPathOnce()
        {
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);
            client.Setup(c => c.ReadKeyValueV2SecretAsync("app/db", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<string, object> {["user"] = "u", ["password"] = "p"});
            client.Setup(c => c.ReadKeyValueV2SecretAsync("app/redis", It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<string, object> {["value"] = "r"});

            var result = await CreateService(client).GetSecretsAsync(
                ["app/db#user", "/app/db#password", "app/redis", "app/db#user"],
                TestContext.Current.CancellationToken);

            Assert.Equal(new Dictionary<string, string>
            {
                ["app/db#user"] = "u",
                ["/app/db#password"] = "p",
                ["app/redis"] = "r"
            }, result);
            client.Verify(c => c.ReadKeyValueV2SecretAsync("app/db", It.IsAny<CancellationToken>()), Times.Once);
            client.Verify(c => c.ReadKeyValueV2SecretAsync("app/redis", It.IsAny<CancellationToken>()),
                Times.Once);
            client.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task EmptyList_DoesNotCallVault()
        {
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);

            var result = await CreateService(client).GetSecretsAsync([], TestContext.Current.CancellationToken);

            Assert.Empty(result);
            client.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task AnyInvalidKey_FailsBeforeCallingVault()
        {
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);

            await Assert.ThrowsAsync<ApiSecretManagerException>(() =>
                CreateService(client).GetSecretsAsync(["good", "bad key"], TestContext.Current.CancellationToken));

            client.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task PassesCancellationToken()
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var client = new Mock<IVaultClientWrapper>(MockBehavior.Strict);
            // ReSharper disable once AccessToDisposedClosure
            client.Setup(c => c.ReadKeyValueV2SecretAsync("a", cts.Token))
                .ReturnsAsync(new Dictionary<string, object> {["value"] = "v"});

            var result = await CreateService(client).GetSecretsAsync(["a"], cts.Token);

            Assert.Equal("v", result["a"]);
            client.VerifyAll();
        }
    }
}
