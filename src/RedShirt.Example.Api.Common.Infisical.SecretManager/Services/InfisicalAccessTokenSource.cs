using RedShirt.Example.Api.Common.Infisical.SecretManager.Clients;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.Services;

internal interface IInfisicalAccessTokenSource
{
    /// <summary>
    ///     Get a current access token, logging in when there is none or it is close to expiring.
    /// </summary>
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Forget <paramref name="accessToken" /> if it is still the cached token, so the next call logs in.
    /// </summary>
    void Invalidate(string accessToken);
}

/// <summary>
///     Caches the Universal Auth access token and logs in again shortly before it expires.
///     Concurrent callers share a single login.
/// </summary>
internal sealed class InfisicalAccessTokenSource(IInfisicalApiClient apiClient, TimeProvider timeProvider)
    : IInfisicalAccessTokenSource, IDisposable
{
    /// <summary>
    ///     Refresh this long before expiry at most. Short-lived tokens refresh at 90% of their lifetime instead.
    /// </summary>
    internal static readonly TimeSpan MaxRefreshMargin = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _loginLock = new(1, 1);
    private volatile CachedToken? _current;

    public void Dispose()
    {
        _loginLock.Dispose();
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (TryGetCurrent(out var token))
        {
            return token;
        }

        await _loginLock.WaitAsync(cancellationToken);
        try
        {
            // Another caller may have logged in while this one waited.
            if (TryGetCurrent(out token))
            {
                return token;
            }

            var response = await apiClient.LoginAsync(cancellationToken);
            var lifetime = TimeSpan.FromSeconds(Math.Max(0, response.ExpiresIn));
            var margin = TimeSpan.FromTicks(Math.Min(MaxRefreshMargin.Ticks, lifetime.Ticks / 10));

            _current = new CachedToken(response.AccessToken!, timeProvider.GetUtcNow() + lifetime - margin);
            return response.AccessToken!;
        }
        finally
        {
            _loginLock.Release();
        }
    }

    public void Invalidate(string accessToken)
    {
        var current = _current;
        if (current is not null && current.Value == accessToken)
        {
            Interlocked.CompareExchange(ref _current, null, current);
        }
    }

    private bool TryGetCurrent(out string token)
    {
        var current = _current;
        if (current is not null && timeProvider.GetUtcNow() < current.RefreshAt)
        {
            token = current.Value;
            return true;
        }

        token = string.Empty;
        return false;
    }

    private sealed record CachedToken(string Value, DateTimeOffset RefreshAt);
}
