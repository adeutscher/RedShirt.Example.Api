using RedShirt.Example.Api.Common.Distributed.Models;
using RedShirt.Example.Api.Common.Distributed.Services.Abstractions;
using RedShirt.Example.Api.Common.Exceptions.Responses;
using RedShirt.Example.Api.Common.FileStorage.Services;
using RedShirt.Example.Api.Upload.Core.Configuration;
using RedShirt.Example.Api.Upload.Core.Events;
using RedShirt.Example.Api.Upload.Core.Models;
using RedShirt.Example.Api.Upload.Core.Models.Requests;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;
using RedShirt.Example.Api.Upload.Implementation.Aggregates;
using RedShirt.Example.Api.Upload.Implementation.Repositories;
using RedShirt.Example.Api.Upload.Implementation.Services;
using RedShirt.Example.Api.Upload.Implementation.UnitTests.Support;

namespace RedShirt.Example.Api.Upload.Implementation.UnitTests.Tests.Services;

public class UploadServicePresignedTests
{
    private const string Bucket = "unverified-uploads";
    private const string Key = "user-id/key";
    private const string MultipartId = "multipart-id";
    private const long PartSize = UploadOptions.MinPartSizeBytes;
    private static readonly Guid UploadId = Guid.NewGuid();

    // Two full parts and a 100-byte third.
    private static readonly long MultipartFileSize = PartSize * 2 + 100;

    private readonly Mock<IUploadEventBroadcaster> _broadcaster = new();
    private readonly Mock<IFileStorageService> _fileStorage = new();
    private readonly Mock<IAbstractedLock> _lock = new();
    private readonly Mock<IAbstractedLockService> _lockService = new();
    private readonly Mock<IUploadRepository> _repository = new();

    private static UploadAggregate SinglePutUploading => UploadAggregateTestSupport.Rehydrate(UploadId,
        UploadAggregateTestSupport.CreatedPresigned(UploadId, Key, 1024, 1024, 1));

    private static UploadAggregate MultipartUploading => UploadAggregateTestSupport.Rehydrate(UploadId,
        UploadAggregateTestSupport.CreatedPresigned(UploadId, Key, MultipartFileSize, PartSize, 3, MultipartId));

    private static UploadSummaryModel Summary(UploadState state)
    {
        return new UploadSummaryModel
        {
            Id = UploadId,
            DateCreatedUtc = DateTime.UtcNow,
            DateUpdatedUtc = DateTime.UtcNow,
            UploadedByUserId = "user-id",
            State = state,
            FileName = "file.txt",
            IsValidated = false,
            IsRejected = false
        };
    }

    private static UploadOptions Options(long threshold = 1_000_000)
    {
        return new UploadOptions
        {
            BucketUnverifiedItems = Bucket,
            BucketVerifiedItems = "verified-uploads",
            MultipartThresholdBytes = threshold,
            MultipartPartSizeBytes = PartSize
        };
    }

    private UploadService CreateService(UploadAggregate? aggregate = null, UploadOptions? options = null)
    {
        if (aggregate is not null)
        {
            _repository.Setup(x => x.GetAggregateFromEventsAsync(UploadId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(aggregate);
        }

        return new UploadService(_repository.Object, _fileStorage.Object, _broadcaster.Object, _lockService.Object,
            Microsoft.Extensions.Options.Options.Create(options ?? Options()));
    }

    private static UploadServiceCreateRequest CreateRequest(long fileSizeBytes)
    {
        return new UploadServiceCreateRequest
        {
            FileName = "file.txt",
            FileSizeBytes = fileSizeBytes,
            Sha256Checksum = UploadAggregateTestSupport.Checksum.ToUpperInvariant(),
            UploadedByUserId = "user-id",
            UploadedByUsername = "user",
            UploaderIpAddress = "203.0.113.10",
            IdempotencyKey = "idem-key"
        };
    }

    public UploadServicePresignedTests()
    {
        _lock.SetupGet(x => x.IsAcquired).Returns(true);
        _lockService.Setup(x => x.GetLockAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_lock.Object);
        _repository.Setup(x => x.AppendEventAsync(UploadId, It.IsAny<UploadEventType>(), It.IsAny<object>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Summary(UploadState.NotValidated));
        _fileStorage.Setup(x => x.GetPresignedUploadUrlAsync(Bucket, It.IsAny<string>(), It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync("http://storage.test/single");
        _fileStorage.Setup(x => x.GetPresignedPartUploadUrlAsync(Bucket, It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string _, string _, int partNumber, TimeSpan _, CancellationToken _) =>
                $"http://storage.test/part-{partNumber}");
    }

    [Fact]
    public async Task CompleteAsync_ForMultipart_JoinsParts()
    {
        IReadOnlyList<FileStoragePart> parts =
        [
            new(2, PartSize, "etag-2"),
            new(1, PartSize, "etag-1"),
            new(3, 100, "etag-3")
        ];
        _fileStorage.Setup(x => x.ListPartsAsync(Bucket, Key, MultipartId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(parts);
        _fileStorage.Setup(x => x.GetObjectSizeAsync(Bucket, Key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MultipartFileSize);

        await CreateService(MultipartUploading).CompleteAsync(UploadId, TestContext.Current.CancellationToken);

        _fileStorage.Verify(x => x.CompleteMultipartUploadAsync(Bucket, Key, MultipartId,
            It.Is<IReadOnlyList<FileStoragePart>>(p => p.Count == 3), It.IsAny<CancellationToken>()), Times.Once);
        _repository.Verify(x => x.AppendEventAsync(UploadId, UploadEventType.Completed, It.IsAny<object>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CompleteAsync_ForSinglePut_RecordsCompletedEvent_WithDeclaredDetails()
    {
        _fileStorage.Setup(x => x.GetObjectSizeAsync(Bucket, Key, It.IsAny<CancellationToken>())).ReturnsAsync(1024);

        await CreateService(SinglePutUploading).CompleteAsync(UploadId, TestContext.Current.CancellationToken);

        _repository.Verify(x => x.AppendEventAsync(UploadId, UploadEventType.Completed,
            It.Is<UploadCompletedEvent>(e => e.StorageObjectKey == Key
                                             && e.FileSizeBytes == 1024
                                             && e.Sha256Checksum == UploadAggregateTestSupport.Checksum),
            It.IsAny<CancellationToken>()), Times.Once);
        _broadcaster.Verify(x => x.BroadcastUploadCompletedAsync(It.IsAny<UploadCompletedEvent>(),
            It.IsAny<UploadSummaryModel>(), It.IsAny<CancellationToken>()), Times.Once);
        _lock.Verify(x => x.UnlockAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CompleteAsync_WhenLockHeldElsewhere_ThrowsConflictException()
    {
        _lock.SetupGet(x => x.IsAcquired).Returns(false);

        await Assert.ThrowsAsync<ConflictException>(() =>
            CreateService(SinglePutUploading).CompleteAsync(UploadId, TestContext.Current.CancellationToken));

        _repository.Verify(x => x.GetAggregateFromEventsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CompleteAsync_WhenNothingUploaded_ThrowsConflictException()
    {
        _fileStorage.Setup(x => x.GetObjectSizeAsync(Bucket, Key, It.IsAny<CancellationToken>()))
            .ReturnsAsync((long?) null);

        await Assert.ThrowsAsync<ConflictException>(() =>
            CreateService(SinglePutUploading).CompleteAsync(UploadId, TestContext.Current.CancellationToken));

        _repository.Verify(x => x.AppendEventAsync(It.IsAny<Guid>(), It.IsAny<UploadEventType>(),
            It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
        _lock.Verify(x => x.UnlockAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CompleteAsync_WhenPartMissingOrShort_ThrowsConflictNamingParts()
    {
        IReadOnlyList<FileStoragePart> parts =
        [
            new(1, PartSize, "etag-1"),
            new(3, 99, "etag-3")
        ];
        _fileStorage.Setup(x => x.ListPartsAsync(Bucket, Key, MultipartId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(parts);

        var exception = await Assert.ThrowsAsync<ConflictException>(() =>
            CreateService(MultipartUploading).CompleteAsync(UploadId, TestContext.Current.CancellationToken));

        Assert.Contains("2, 3", exception.Message);
        _fileStorage.Verify(x => x.CompleteMultipartUploadAsync(It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<IReadOnlyList<FileStoragePart>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CompleteAsync_WhenStorageAlreadyJoinedParts_ChecksObjectAndRecordsEvent()
    {
        // A previous completion joined the parts but failed before recording the event.
        _fileStorage.Setup(x => x.ListPartsAsync(Bucket, Key, MultipartId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<FileStoragePart>?) null);
        _fileStorage.Setup(x => x.GetObjectSizeAsync(Bucket, Key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MultipartFileSize);

        await CreateService(MultipartUploading).CompleteAsync(UploadId, TestContext.Current.CancellationToken);

        _repository.Verify(x => x.AppendEventAsync(UploadId, UploadEventType.Completed, It.IsAny<object>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CompleteAsync_WhenStoredSizeDiffers_ThrowsConflictException()
    {
        _fileStorage.Setup(x => x.GetObjectSizeAsync(Bucket, Key, It.IsAny<CancellationToken>())).ReturnsAsync(1000);

        var exception = await Assert.ThrowsAsync<ConflictException>(() =>
            CreateService(SinglePutUploading).CompleteAsync(UploadId, TestContext.Current.CancellationToken));

        Assert.Contains("1000", exception.Message);
    }

    [Fact]
    public async Task CreateAsync_ForLargeFile_StartsMultipartUpload_AndSignsEveryPart()
    {
        _fileStorage.Setup(x => x.StartMultipartUploadAsync(Bucket, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MultipartId);
        _repository.Setup(x => x.AppendEventAsync(It.IsAny<Guid>(), UploadEventType.Created, It.IsAny<object>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, UploadEventType, object, CancellationToken>((id, _, payload, _) =>
                _repository.Setup(x => x.GetAggregateFromEventsAsync(id, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(UploadAggregateTestSupport.Rehydrate(id, (UploadEventType.Created, payload))))
            .ReturnsAsync(Summary(UploadState.Uploading));

        var result = await CreateService(options: Options(PartSize))
            .CreateAsync(CreateRequest(MultipartFileSize), TestContext.Current.CancellationToken);

        Assert.True(result.IsMultipart);
        Assert.Equal(3, result.PartCount);
        Assert.Equal([1, 2, 3], result.Parts.Select(p => p.PartNumber));
        Assert.Equal([0, PartSize, PartSize * 2], result.Parts.Select(p => p.OffsetBytes));
        Assert.Equal([PartSize, PartSize, 100L], result.Parts.Select(p => p.SizeBytes));
        Assert.Equal("http://storage.test/part-3", result.Parts[2].UploadUrl);
    }

    [Fact]
    public async Task CreateAsync_ForSmallFile_RecordsDeclaredDetails_AndReturnsOneLink()
    {
        object? createdPayload = null;
        _repository.Setup(x => x.AppendEventAsync(It.IsAny<Guid>(), UploadEventType.Created, It.IsAny<object>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, UploadEventType, object, CancellationToken>((id, _, payload, _) =>
            {
                createdPayload = payload;
                _repository.Setup(x => x.GetAggregateFromEventsAsync(id, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(UploadAggregateTestSupport.Rehydrate(id, (UploadEventType.Created, payload)));
            })
            .ReturnsAsync(Summary(UploadState.Uploading));

        var result = await CreateService().CreateAsync(CreateRequest(1024), TestContext.Current.CancellationToken);

        Assert.False(result.IsMultipart);
        var link = Assert.Single(result.Parts);
        Assert.Equal(1, link.PartNumber);
        Assert.Equal(0, link.OffsetBytes);
        Assert.Equal(1024, link.SizeBytes);
        Assert.Equal("http://storage.test/single", link.UploadUrl);
        var created = Assert.IsType<UploadCreatedEvent>(createdPayload);
        Assert.Equal(1024, created.DeclaredFileSizeBytes);
        Assert.Equal(UploadAggregateTestSupport.Checksum, created.DeclaredSha256Checksum);
        Assert.Null(created.MultipartUploadId);
        _fileStorage.Verify(
            x => x.StartMultipartUploadAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CreateAsync_WhenRecordingFails_AbortsMultipartUpload()
    {
        _fileStorage.Setup(x => x.StartMultipartUploadAsync(Bucket, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MultipartId);
        _repository.Setup(x => x.AppendEventAsync(It.IsAny<Guid>(), UploadEventType.Created, It.IsAny<object>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database down"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(options: Options(PartSize))
            .CreateAsync(CreateRequest(MultipartFileSize), TestContext.Current.CancellationToken));

        _fileStorage.Verify(x => x.AbortMultipartUploadAsync(Bucket, It.IsAny<string>(), MultipartId,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_WhileUploading_AbortsMultipartUpload()
    {
        _broadcaster.Setup(x => x.BroadcastUploadDeletedAsync(It.IsAny<UploadDeletedEvent>(),
            It.IsAny<UploadSummaryModel>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await CreateService(MultipartUploading).DeleteAsync(UploadId, TestContext.Current.CancellationToken);

        _fileStorage.Verify(x => x.AbortMultipartUploadAsync(Bucket, Key, MultipartId,
            It.IsAny<CancellationToken>()), Times.Once);
        _fileStorage.Verify(x => x.DeleteAsync(Bucket, Key, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetUploadLinksAsync_SignsRequestedParts()
    {
        var result = await CreateService(MultipartUploading).GetUploadLinksAsync(
            new UploadServiceUploadLinksRequest {UploadId = UploadId, PartNumbers = [3, 2, 3]},
            TestContext.Current.CancellationToken);

        Assert.Equal([2, 3], result.Select(p => p.PartNumber));
        Assert.Equal(100, result[1].SizeBytes);
    }

    [Fact]
    public async Task GetUploadLinksAsync_WhenPartOutOfRange_ThrowsBadRequestException()
    {
        await Assert.ThrowsAsync<BadRequestException>(() => CreateService(MultipartUploading).GetUploadLinksAsync(
            new UploadServiceUploadLinksRequest {UploadId = UploadId, PartNumbers = [4]},
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetUploadLinksAsync_WhenUploadCompleted_ThrowsConflictException()
    {
        var completed = UploadAggregateTestSupport.Rehydrate(UploadId,
            UploadAggregateTestSupport.CreatedPresigned(UploadId, Key, 1024, 1024, 1),
            UploadAggregateTestSupport.Completed(UploadId, Key));

        await Assert.ThrowsAsync<ConflictException>(() => CreateService(completed).GetUploadLinksAsync(
            new UploadServiceUploadLinksRequest {UploadId = UploadId}, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetUploadLinksAsync_WhenUploadWasStreamed_ThrowsConflictException()
    {
        var streamed = UploadAggregateTestSupport.Rehydrate(UploadId, UploadAggregateTestSupport.Created(UploadId));

        await Assert.ThrowsAsync<ConflictException>(() => CreateService(streamed).GetUploadLinksAsync(
            new UploadServiceUploadLinksRequest {UploadId = UploadId}, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(1, false, 1)]
    [InlineData(1_000_000, false, 1)]
    [InlineData(1_000_001, true, 1)]
    [InlineData(PartSize * 3, true, 3)]
    [InlineData(PartSize * 3 + 1, true, 4)]
    public void PlanParts_SplitsAboveThreshold(long fileSizeBytes, bool isMultipart, int partCount)
    {
        var plan = UploadService.PlanParts(fileSizeBytes, Options());

        Assert.Equal(isMultipart, plan.IsMultipart);
        Assert.Equal(partCount, plan.PartCount);
        Assert.Equal(isMultipart ? PartSize : fileSizeBytes, plan.PartSizeBytes);
    }

    [Fact]
    public void PlanParts_WhenPartSizeMisconfigured_ThrowsInvalidOperationException()
    {
        var options = new UploadOptions {MultipartThresholdBytes = 10, MultipartPartSizeBytes = 1024};

        Assert.Throws<InvalidOperationException>(() => UploadService.PlanParts(100, options));
    }

    [Fact]
    public void PlanParts_WhenTooManyParts_ThrowsBadRequestException()
    {
        Assert.Throws<BadRequestException>(() =>
            UploadService.PlanParts(PartSize * UploadOptions.MaxParts + 1, Options()));
    }
}