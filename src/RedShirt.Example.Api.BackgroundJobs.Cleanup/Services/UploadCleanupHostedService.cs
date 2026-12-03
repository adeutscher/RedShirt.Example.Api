using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.BackgroundJobs.Cleanup.Configuration;
using RedShirt.Example.Api.Common.Exceptions.Responses;
using RedShirt.Example.Api.Core.UseCases.Upload.Commands.Expire;
using RedShirt.Example.Api.Core.UseCases.Upload.Queries.SearchRecords;
using RedShirt.Example.Api.Upload.Core.Models;

namespace RedShirt.Example.Api.BackgroundJobs.Cleanup.Services;

/// <summary>
///     Periodically expires uploads still <see cref="UploadState.Uploading" /> longer after they started than the
///     configured expiry. It finds them with the upload search query and expires them one at a time with the expire
///     command, which removes what storage holds for them.
///     <para>
///         Every API instance with cleanup enabled runs this. That is safe: an upload that another instance already
///         expired, or that its client completed in the meantime, is skipped.
///     </para>
/// </summary>
internal sealed class UploadCleanupHostedService(
    IServiceScopeFactory serviceScopeFactory,
    TimeProvider timeProvider,
    IOptions<UploadCleanupOptions> options,
    ILogger<UploadCleanupHostedService> logger) : BackgroundService
{
    internal const int PageSize = 100;
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private async Task<bool> TryExpireAsync(IExpireUploadCommandHandler expireHandler, Guid id, DateTime cutoff,
        CancellationToken cancellationToken)
    {
        try
        {
            await expireHandler.Handle(new ExpireUploadCommand(id, cutoff), cancellationToken);
            return true;
        }
        catch (Exception e) when (e is ResourceNotFoundException or BadRequestException or ConflictException)
        {
            // Purged, expired by another instance, or completed since the search. Not ours to expire now.
            logger.LogDebug("Skipped expiring upload {Id}: {Reason}", id, e.GetType().Name);
            return false;
        }
    }

    /// <summary>
    ///     Expires every upload still uploading that started before the expiry cutoff.
    /// </summary>
    /// <returns>The number of uploads expired.</returns>
    internal async Task<int> CleanUpAsync(CancellationToken cancellationToken)
    {
        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddHours(-options.Value.AbandonedUploadExpiryHours);

        await using var scope = serviceScopeFactory.CreateAsyncScope();
        var searchHandler = scope.ServiceProvider.GetRequiredService<ISearchUploadRecordsQueryHandler>();
        var expireHandler = scope.ServiceProvider.GetRequiredService<IExpireUploadCommandHandler>();

        var expired = 0;
        while (true)
        {
            // Expired uploads drop out of the results, so each search returns the next page.
            var page = await searchHandler.Handle(
                new SearchUploadRecordsQuery(PageSize, cutoff, null, null, null, null, UploadState.Uploading, null,
                    null, null, null, null, null, null, null, null),
                cancellationToken);
            if (page.Records.Count == 0)
            {
                break;
            }

            var expiredFromPage = 0;
            foreach (var upload in page.Records)
            {
                if (await TryExpireAsync(expireHandler, upload.Id, cutoff, cancellationToken))
                {
                    expiredFromPage++;
                }
            }

            expired += expiredFromPage;

            // Guards against searching forever when every upload on a page is skipped.
            if (expiredFromPage == 0)
            {
                break;
            }
        }

        if (expired > 0)
        {
            logger.LogInformation("Expired {Count} uploads that started before {Cutoff:O} and were never completed",
                expired, cutoff);
        }

        return expired;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.CleanupEnabled)
        {
            logger.LogInformation("Upload cleanup is disabled");
            return;
        }

        logger.LogInformation("Upload cleanup started, expiring uploads not completed within {ExpiryHours} hours",
            options.Value.AbandonedUploadExpiryHours);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CleanUpAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                // Typically the database or storage being unavailable. The next run tries again.
                logger.LogError(e, "Unexpected error cleaning up uploads");
            }

            try
            {
                await Task.Delay(Interval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        logger.LogInformation("Upload cleanup stopped");
    }
}
