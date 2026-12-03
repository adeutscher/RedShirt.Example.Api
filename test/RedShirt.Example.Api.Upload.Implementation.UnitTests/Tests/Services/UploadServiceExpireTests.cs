using Microsoft.Extensions.Options;
using RedShirt.Example.Api.Common.Distributed.Models;
using RedShirt.Example.Api.Common.Distributed.Services.Abstractions;
using RedShirt.Example.Api.Common.Exceptions.Responses;
using RedShirt.Example.Api.Common.FileStorage.Services;
using RedShirt.Example.Api.Upload.Core.Configuration;
using RedShirt.Example.Api.Upload.Core.Events;
using RedShirt.Example.Api.Upload.Core.Models;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;
using RedShirt.Example.Api.Upload.Implementation.Aggregates;
using RedShirt.Example.Api.Upload.Implementation.Repositories;
using RedShirt.Example.Api.Upload.Implementation.Services;
using RedShirt.Example.Api.Upload.Implementation.UnitTests.Support;

namespace RedShirt.Example.Api.Upload.Implementation.UnitTests.Tests.Services;

public class UploadServiceExpireTests
{
    private const string Bucket = "unverified-uploads";
    private const string Key = "user-id/key";
    private const string MultipartId = "multipart-id";
    private static readonly Guid UploadId = Guid.NewGuid();

    // Rehydrated events are dated now, so this cutoff makes them old enough to expire.
    private static readonly DateTime PastCutoff = DateTime.UtcNow.AddHours(1);

    private readonly Mock<IUploadEventBroadcaster> _broadcaster = new();
    private readonly Mock<IFileStorageService> _fileStorage = new();
    private readonly Mock<IAbstractedLock> _lock = new();
    private readonly Mock<IAbstractedLockService> _lockService = new();
    private readonly Mock<IUploadRepository> _repository = new();

    public UploadServiceExpireTests()
    {
        _lock.SetupGet(x => x.IsAcquired).Returns(true);
        _lockService.Setup(x => x.GetLockAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_lock.Object);
        _repository.Setup(x => x.AppendEventAsync(UploadId, UploadEventType.Expired, It.IsAny<object>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UploadSummaryModel
            {
                Id = UploadId,
                DateCreatedUtc = DateTime.UtcNow,
                DateUpdatedUtc = DateTime.UtcNow,
                UploadedByUserId = "user-id",
                State = UploadState.Expired,
                FileName = "file.txt",
                IsValidated = false,
                IsRejected = false
            });
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static UploadAggregate SinglePutUploading => UploadAggregateTestSupport.Rehydrate(UploadId,
        UploadAggregateTestSupport.CreatedPresigned(UploadId, Key, 1024, 1024, 1));

    private static UploadAggregate MultipartUploading => UploadAggregateTestSupport.Rehydrate(UploadId,
        UploadAggregateTestSupport.CreatedPresigned(UploadId, Key, UploadOptions.MinPartSizeBytes * 2,
            UploadOptions.MinPartSizeBytes, 2, MultipartId));

    private UploadService CreateService(UploadAggregate aggregate)
    {
        _repository.Setup(x => x.GetAggregateFromEventsAsync(UploadId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        return new UploadService(_repository.Object, _fileStorage.Object, _broadcaster.Object, _lockService.Object,
            Options.Create(new UploadOptions {BucketUnverifiedItems = Bucket}));
    }

    private void VerifyNotExpired()
    {
        _repository.Verify(x => x.AppendEventAsync(It.IsAny<Guid>(), It.IsAny<UploadEventType>(), It.IsAny<object>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _fileStorage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExpireAsync_ForSinglePut_DeletesObject_RecordsAndBroadcastsExpiry()
    {
        var summary = await CreateService(SinglePutUploading).ExpireAsync(UploadId, PastCutoff, Token);

        Assert.Equal(UploadState.Expired, summary.State);
        _fileStorage.Verify(x => x.DeleteAsync(Bucket, Key, It.IsAny<CancellationToken>()), Times.Once);
        _fileStorage.Verify(x => x.AbortMultipartUploadAsync(It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.Verify(x => x.AppendEventAsync(UploadId, UploadEventType.Expired,
            It.Is<UploadExpiredEvent>(e => e.UploadId == UploadId), It.IsAny<CancellationToken>()), Times.Once);
        _broadcaster.Verify(x => x.BroadcastUploadExpiredAsync(It.Is<UploadExpiredEvent>(e => e.UploadId == UploadId),
            summary, It.IsAny<CancellationToken>()), Times.Once);
        _lockService.Verify(x => x.GetLockAsync(UploadService.CompletionLockKey(UploadId),
            It.IsAny<CancellationToken>()), Times.Once);
        _lock.Verify(x => x.UnlockAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExpireAsync_ForMultipart_AbortsMultipartUpload()
    {
        await CreateService(MultipartUploading).ExpireAsync(UploadId, PastCutoff, Token);

        _fileStorage.Verify(x => x.AbortMultipartUploadAsync(Bucket, Key, MultipartId, It.IsAny<CancellationToken>()),
            Times.Once);
        _fileStorage.Verify(x => x.DeleteAsync(Bucket, Key, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExpireAsync_ForStreamedUploadLeftUploading_RecordsExpiryWithoutTouchingStorage()
    {
        var aggregate = UploadAggregateTestSupport.Rehydrate(UploadId, UploadAggregateTestSupport.Created(UploadId));

        await CreateService(aggregate).ExpireAsync(UploadId, PastCutoff, Token);

        _fileStorage.VerifyNoOtherCalls();
        _repository.Verify(x => x.AppendEventAsync(UploadId, UploadEventType.Expired, It.IsAny<object>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExpireAsync_WhenCompletedMeanwhile_ThrowsConflictException()
    {
        var completed = UploadAggregateTestSupport.Rehydrate(UploadId,
            UploadAggregateTestSupport.CreatedPresigned(UploadId, Key, 1024, 1024, 1),
            UploadAggregateTestSupport.Completed(UploadId, Key));

        await Assert.ThrowsAsync<ConflictException>(() =>
            CreateService(completed).ExpireAsync(UploadId, PastCutoff, Token));

        VerifyNotExpired();
        _lock.Verify(x => x.UnlockAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExpireAsync_WhenAlreadyExpired_ThrowsConflictException()
    {
        var expired = UploadAggregateTestSupport.Rehydrate(UploadId,
            UploadAggregateTestSupport.CreatedPresigned(UploadId, Key, 1024, 1024, 1),
            UploadAggregateTestSupport.Expired(UploadId));

        await Assert.ThrowsAsync<ConflictException>(() =>
            CreateService(expired).ExpireAsync(UploadId, PastCutoff, Token));

        VerifyNotExpired();
    }

    [Fact]
    public async Task ExpireAsync_WhenNewerThanCutoff_ThrowsConflictException()
    {
        await Assert.ThrowsAsync<ConflictException>(() =>
            CreateService(SinglePutUploading).ExpireAsync(UploadId, DateTime.UtcNow.AddHours(-1), Token));

        VerifyNotExpired();
    }

    [Fact]
    public async Task ExpireAsync_WhenNotFound_ThrowsResourceNotFoundException()
    {
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            CreateService(new UploadAggregate()).ExpireAsync(UploadId, PastCutoff, Token));

        VerifyNotExpired();
    }

    [Fact]
    public async Task ExpireAsync_WhenCompletionHoldsLock_ThrowsConflictException_WithoutReading()
    {
        _lock.SetupGet(x => x.IsAcquired).Returns(false);

        await Assert.ThrowsAsync<ConflictException>(() =>
            CreateService(SinglePutUploading).ExpireAsync(UploadId, PastCutoff, Token));

        _repository.Verify(x => x.GetAggregateFromEventsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        VerifyNotExpired();
    }

    [Fact]
    public async Task ExpireAsync_WhenStorageFails_DoesNotRecordExpiry_AndUnlocks()
    {
        _fileStorage.Setup(x => x.DeleteAsync(Bucket, Key, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("storage unavailable"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateService(SinglePutUploading).ExpireAsync(UploadId, PastCutoff, Token));

        _repository.Verify(x => x.AppendEventAsync(It.IsAny<Guid>(), It.IsAny<UploadEventType>(), It.IsAny<object>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _lock.Verify(x => x.UnlockAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_WhenExpired_ThrowsBadRequestException()
    {
        var expired = UploadAggregateTestSupport.Rehydrate(UploadId,
            UploadAggregateTestSupport.CreatedPresigned(UploadId, Key, 1024, 1024, 1),
            UploadAggregateTestSupport.Expired(UploadId));

        await Assert.ThrowsAsync<BadRequestException>(() => CreateService(expired).DeleteAsync(UploadId, Token));

        VerifyNotExpired();
    }

    [Fact]
    public async Task GetDownloadLinkAsync_WhenExpired_ThrowsBadRequestException()
    {
        var expired = UploadAggregateTestSupport.Rehydrate(UploadId,
            UploadAggregateTestSupport.CreatedPresigned(UploadId, Key, 1024, 1024, 1),
            UploadAggregateTestSupport.Expired(UploadId));

        await Assert.ThrowsAsync<BadRequestException>(() =>
            CreateService(expired).GetDownloadLinkAsync(UploadId, Token));
    }
}
