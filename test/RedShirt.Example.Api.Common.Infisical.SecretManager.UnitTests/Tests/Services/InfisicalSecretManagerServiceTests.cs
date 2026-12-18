using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Clients;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Models;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Services;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Services.Resilience;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using System.Net;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.UnitTests.Tests.Services;

public class InfisicalSecretManagerServiceTests
{
    private sealed class PassthroughRetryWrapper : IInfisicalRetryWrapperService
    {
        public int Calls { get; private set; }

        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> func, CancellationToken cancellationToken = default)
        {
            Calls++;
            return func(cancellationToken);
        }
    }

    private readonly Mock<IInfisicalApiClient> _api = new(MockBehavior.Strict);
    private readonly PassthroughRetryWrapper _retry = new();
    private readonly Mock<IInfisicalAccessTokenSource> _tokens = new(MockBehavior.Strict);

    private InfisicalSecretManagerService CreateService(string? secretPath = "/api")
    {
        return new InfisicalSecretManagerService(_api.Object, _tokens.Object, _retry,
            Options.Create(new InfisicalConfigurationModel {SecretPath = secretPath}));
    }

    [Fact]
    public async Task GetSecretAsync_ReadsFromConfiguredFolder()
    {
        _tokens.Setup(t => t.GetAccessTokenAsync(TestContext.Current.CancellationToken)).ReturnsAsync("tok");
        _api.Setup(a => a.GetSecretValueAsync("tok", new InfisicalSecretReference("/api", "DB_PASSWORD"),
                TestContext.Current.CancellationToken))
            .ReturnsAsync("v");

        var result = await CreateService().GetSecretAsync("DB_PASSWORD", TestContext.Current.CancellationToken);

        Assert.Equal("v", result);
        Assert.Equal(1, _retry.Calls);
    }

    [Fact]
    public async Task GetSecretAsync_Unauthorized_InvalidatesAndRetriesOnce()
    {
        _tokens.SetupSequence(t => t.GetAccessTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync("old")
            .ReturnsAsync("new");
        _tokens.Setup(t => t.Invalidate("old"));
        _api.Setup(a => a.GetSecretValueAsync("old", It.IsAny<InfisicalSecretReference>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("expired", null, HttpStatusCode.Unauthorized));
        _api.Setup(a => a.GetSecretValueAsync("new", It.IsAny<InfisicalSecretReference>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("v");

        var result = await CreateService().GetSecretAsync("A", TestContext.Current.CancellationToken);

        Assert.Equal("v", result);
        _tokens.Verify(t => t.Invalidate("old"), Times.Once);
    }

    [Fact]
    public async Task GetSecretAsync_UnauthorizedTwice_Throws()
    {
        _tokens.Setup(t => t.GetAccessTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync("tok");
        _tokens.Setup(t => t.Invalidate("tok"));
        _api.Setup(a => a.GetSecretValueAsync("tok", It.IsAny<InfisicalSecretReference>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("revoked", null, HttpStatusCode.Unauthorized));

        var thrown = await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateService().GetSecretAsync("A", TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Unauthorized, thrown.StatusCode);
        _api.Verify(a => a.GetSecretValueAsync("tok", It.IsAny<InfisicalSecretReference>(),
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task GetSecretAsync_NotFound_DoesNotReauthenticate()
    {
        _tokens.Setup(t => t.GetAccessTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync("tok");
        _api.Setup(a => a.GetSecretValueAsync("tok", It.IsAny<InfisicalSecretReference>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("missing", null, HttpStatusCode.NotFound));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateService().GetSecretAsync("A", TestContext.Current.CancellationToken));

        _tokens.Verify(t => t.Invalidate(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task GetSecretAsync_InvalidKey_DoesNotCallInfisical()
    {
        await Assert.ThrowsAsync<ApiSecretManagerException>(() =>
            CreateService().GetSecretAsync("a b", TestContext.Current.CancellationToken));

        _api.VerifyNoOtherCalls();
        _tokens.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetSecretsAsync_DeduplicatesAndResolvesEachKey()
    {
        _tokens.Setup(t => t.GetAccessTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync("tok");
        _api.Setup(a => a.GetSecretValueAsync("tok", new InfisicalSecretReference("/", "ROOT"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("root");
        _api.Setup(a => a.GetSecretValueAsync("tok", new InfisicalSecretReference("/redis", "connection-string"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("redis");

        var result = await CreateService(null).GetSecretsAsync(
            ["ROOT", "/redis/connection-string", "ROOT"], TestContext.Current.CancellationToken);

        Assert.Equal(new Dictionary<string, string>
        {
            ["ROOT"] = "root",
            ["/redis/connection-string"] = "redis"
        }, result);
        Assert.Equal(2, _retry.Calls);
    }

    [Fact]
    public async Task GetSecretsAsync_AnyInvalidKey_FailsBeforeCallingInfisical()
    {
        await Assert.ThrowsAsync<ApiSecretManagerException>(() =>
            CreateService().GetSecretsAsync(["GOOD", "../BAD"], TestContext.Current.CancellationToken));

        _api.VerifyNoOtherCalls();
        _tokens.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetSecretsAsync_EmptyList_DoesNothing()
    {
        var result = await CreateService().GetSecretsAsync([], TestContext.Current.CancellationToken);

        Assert.Empty(result);
        _api.VerifyNoOtherCalls();
    }
}
