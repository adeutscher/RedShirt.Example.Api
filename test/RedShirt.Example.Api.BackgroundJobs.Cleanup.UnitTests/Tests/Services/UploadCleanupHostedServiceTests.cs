using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.BackgroundJobs.Cleanup.Configuration;
using RedShirt.Example.Api.BackgroundJobs.Cleanup.Services;
using RedShirt.Example.Api.Common.Exceptions.Responses;
using RedShirt.Example.Api.Core.UseCases.Upload.Commands.Expire;
using RedShirt.Example.Api.Core.UseCases.Upload.Queries.SearchRecords;
using RedShirt.Example.Api.Upload.Core.Models;
using RedShirt.Example.Api.Upload.Core.Models.Responses;

namespace RedShirt.Example.Api.BackgroundJobs.Cleanup.UnitTests.Tests.Services;

public class UploadCleanupHostedServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Cutoff = Now.UtcDateTime.AddHours(-24);

    private readonly Mock<IExpireUploadCommandHandler> _expireHandler = new();
    private readonly Mock<ISearchUploadRecordsQueryHandler> _searchHandler = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static UploadSummaryModel CreateUpload()
    {
        return new UploadSummaryModel
        {
            Id = Guid.NewGuid(),
            DateCreatedUtc = Now.UtcDateTime.AddDays(-2),
            DateUpdatedUtc = Now.UtcDateTime.AddDays(-2),
            UploadedByUserId = "user-id",
            State = UploadState.Uploading,
            FileName = "file.txt",
            IsValidated = false,
            IsRejected = false
        };
    }

    private static UploadSearchResponse Page(params UploadSummaryModel[] records)
    {
        return new UploadSearchResponse {Records = records};
    }

    private UploadCleanupHostedService CreateService(UploadCleanupOptions? options = null)
    {
        var provider = new ServiceCollection()
            .AddSingleton(_searchHandler.Object)
            .AddSingleton(_expireHandler.Object)
            .BuildServiceProvider();

        return new UploadCleanupHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new FixedTimeProvider(Now),
            Options.Create(options ?? new UploadCleanupOptions {CleanupEnabled = true}),
            NullLogger<UploadCleanupHostedService>.Instance);
    }

    [Fact]
    public async Task CleanUpAsync_ExpiresUploadingUploadsStartedBeforeCutoff()
    {
        var first = new[] {CreateUpload(), CreateUpload()};
        var second = CreateUpload();
        var queries = new List<SearchUploadRecordsQuery>();
        var pages = new Queue<UploadSearchResponse>([Page(first), Page(second), Page()]);
        _searchHandler.Setup(x => x.Handle(It.IsAny<SearchUploadRecordsQuery>(), It.IsAny<CancellationToken>()))
            .Callback<SearchUploadRecordsQuery, CancellationToken>((query, _) => queries.Add(query))
            .ReturnsAsync(pages.Dequeue);

        var expired = await CreateService().CleanUpAsync(Token);

        Assert.Equal(3, expired);
        Assert.Equal(3, queries.Count);
        Assert.All(queries, query =>
        {
            Assert.Equal(UploadState.Uploading, query.State);
            Assert.Equal(Cutoff, query.CreatedBeforeUtc);
            Assert.Equal(UploadCleanupHostedService.PageSize, query.PageSize);
            Assert.Null(query.UpdatedBeforeUtc);
            Assert.Null(query.ContinuationToken);
        });
        foreach (var upload in first.Append(second))
        {
            _expireHandler.Verify(x => x.Handle(new ExpireUploadCommand(upload.Id, Cutoff),
                It.IsAny<CancellationToken>()), Times.Once);
        }
    }

    [Fact]
    public async Task CleanUpAsync_UsesConfiguredExpiry()
    {
        var queries = new List<SearchUploadRecordsQuery>();
        _searchHandler.Setup(x => x.Handle(It.IsAny<SearchUploadRecordsQuery>(), It.IsAny<CancellationToken>()))
            .Callback<SearchUploadRecordsQuery, CancellationToken>((query, _) => queries.Add(query))
            .ReturnsAsync(Page());

        await CreateService(new UploadCleanupOptions {CleanupEnabled = true, AbandonedUploadExpiryHours = 2})
            .CleanUpAsync(Token);

        Assert.Equal(Now.UtcDateTime.AddHours(-2), Assert.Single(queries).CreatedBeforeUtc);
    }

    [Fact]
    public async Task CleanUpAsync_SkipsUploadsThatChanged_AndStopsWhenAPageExpiresNothing()
    {
        var purged = CreateUpload();
        var completed = CreateUpload();
        var invalid = CreateUpload();
        // The same page every time, as if the uploads could never be expired.
        _searchHandler.Setup(x => x.Handle(It.IsAny<SearchUploadRecordsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Page(purged, completed, invalid));
        _expireHandler.Setup(x => x.Handle(new ExpireUploadCommand(purged.Id, Cutoff), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ResourceNotFoundException());
        _expireHandler.Setup(x => x.Handle(new ExpireUploadCommand(completed.Id, Cutoff),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ConflictException("completed"));
        _expireHandler.Setup(x => x.Handle(new ExpireUploadCommand(invalid.Id, Cutoff), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new BadRequestException("invalid"));

        var expired = await CreateService().CleanUpAsync(Token);

        Assert.Equal(0, expired);
        _searchHandler.Verify(x => x.Handle(It.IsAny<SearchUploadRecordsQuery>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CleanUpAsync_WhenExpiryFailsUnexpectedly_Throws()
    {
        _searchHandler.Setup(x => x.Handle(It.IsAny<SearchUploadRecordsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Page(CreateUpload()));
        _expireHandler.Setup(x => x.Handle(It.IsAny<ExpireUploadCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("storage unavailable"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService().CleanUpAsync(Token));
    }

    [Fact]
    public async Task ExecuteAsync_WhenDisabled_DoesNothing()
    {
        using var service = CreateService(new UploadCleanupOptions());

        await service.StartAsync(Token);
        await service.ExecuteTask!;

        _searchHandler.VerifyNoOtherCalls();
        _expireHandler.VerifyNoOtherCalls();
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            return utcNow;
        }
    }
}
