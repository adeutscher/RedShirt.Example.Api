using RedShirt.Example.Api.Common.Infisical.SecretManager.Clients;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Models.Api;
using RedShirt.Example.Api.Common.Infisical.SecretManager.Services;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.UnitTests.Tests.Services;

public class InfisicalAccessTokenSourceTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            return Now;
        }
    }

    private static Mock<IInfisicalApiClient> ApiReturning(params (string Token, double ExpiresIn)[] logins)
    {
        var api = new Mock<IInfisicalApiClient>(MockBehavior.Strict);
        var sequence = api.SetupSequence(a => a.LoginAsync(It.IsAny<CancellationToken>()));
        foreach (var (token, expiresIn) in logins)
        {
            sequence = sequence.ReturnsAsync(new InfisicalUniversalAuthLoginResponse
                {AccessToken = token, ExpiresIn = expiresIn});
        }

        return api;
    }

    [Fact]
    public async Task CachesTokenUntilRefreshMargin()
    {
        var time = new ManualTimeProvider();
        var api = ApiReturning(("first", 3600), ("second", 3600));
        using var source = new InfisicalAccessTokenSource(api.Object, time);

        Assert.Equal("first", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));

        // 60 second margin: still cached one second before the refresh point.
        time.Now += TimeSpan.FromSeconds(3600 - 61);
        Assert.Equal("first", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));

        time.Now += TimeSpan.FromSeconds(1);
        Assert.Equal("second", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));
        api.Verify(a => a.LoginAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task ShortLivedToken_RefreshesAtNinetyPercent()
    {
        var time = new ManualTimeProvider();
        var api = ApiReturning(("first", 100), ("second", 100));
        using var source = new InfisicalAccessTokenSource(api.Object, time);

        await source.GetAccessTokenAsync(TestContext.Current.CancellationToken);
        time.Now += TimeSpan.FromSeconds(89);
        Assert.Equal("first", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));
        time.Now += TimeSpan.FromSeconds(1);
        Assert.Equal("second", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ZeroLifetime_IsNotCached()
    {
        var api = ApiReturning(("first", 0), ("second", 0));
        using var source = new InfisicalAccessTokenSource(api.Object, new ManualTimeProvider());

        Assert.Equal("first", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));
        Assert.Equal("second", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Invalidate_CurrentToken_ForcesLogin()
    {
        var api = ApiReturning(("first", 3600), ("second", 3600));
        using var source = new InfisicalAccessTokenSource(api.Object, new ManualTimeProvider());

        var first = await source.GetAccessTokenAsync(TestContext.Current.CancellationToken);
        source.Invalidate(first);

        Assert.Equal("second", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Invalidate_StaleToken_KeepsCurrent()
    {
        var api = ApiReturning(("first", 3600));
        using var source = new InfisicalAccessTokenSource(api.Object, new ManualTimeProvider());

        await source.GetAccessTokenAsync(TestContext.Current.CancellationToken);
        source.Invalidate("some-older-token");

        Assert.Equal("first", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));
        api.Verify(a => a.LoginAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ConcurrentCallers_ShareOneLogin()
    {
        var gate = new TaskCompletionSource<InfisicalUniversalAuthLoginResponse>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new Mock<IInfisicalApiClient>(MockBehavior.Strict);
        api.Setup(a => a.LoginAsync(It.IsAny<CancellationToken>())).Returns(gate.Task);
        using var source = new InfisicalAccessTokenSource(api.Object, new ManualTimeProvider());

        var calls = Enumerable.Range(0, 5)
            .Select(_ => source.GetAccessTokenAsync(TestContext.Current.CancellationToken))
            .ToList();
        gate.SetResult(new InfisicalUniversalAuthLoginResponse {AccessToken = "tok", ExpiresIn = 3600});
        var tokens = await Task.WhenAll(calls);

        Assert.All(tokens, t => Assert.Equal("tok", t));
        api.Verify(a => a.LoginAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task LoginFailure_Propagates_AndNextCallRetries()
    {
        var api = new Mock<IInfisicalApiClient>(MockBehavior.Strict);
        api.SetupSequence(a => a.LoginAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("down"))
            .ReturnsAsync(new InfisicalUniversalAuthLoginResponse {AccessToken = "tok", ExpiresIn = 3600});
        using var source = new InfisicalAccessTokenSource(api.Object, new ManualTimeProvider());

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            source.GetAccessTokenAsync(TestContext.Current.CancellationToken));
        Assert.Equal("tok", await source.GetAccessTokenAsync(TestContext.Current.CancellationToken));
    }
}
