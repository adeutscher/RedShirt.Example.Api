using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using RedShirt.Example.Api.Common.Aws.S3FileStorage.Services;
using RedShirt.Example.Api.Common.Aws.S3FileStorage.UnitTests.Support;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace RedShirt.Example.Api.Common.Aws.S3FileStorage.UnitTests.Tests.Services;

public class S3FileStorageServiceTests
{
    private static string Sha256Hex(byte[] payload)
    {
        return Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
    }

    private static (Mock<IAmazonS3> S3, List<byte> CapturedBody) CreateCapturingS3Mock(long expectedObjectLength)
    {
        var capturedBody = new List<byte>();
        const string uploadId = "test-multipart-upload-id";
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);

        s3.SetupGet(x => x.Config).Returns(new AmazonS3Config
        {
            ServiceURL = "http://localhost:4566",
            ForcePathStyle = true
        });

        // TransferUtility treats non-seekable streams as multipart uploads.
        s3.Setup(x => x.InitiateMultipartUploadAsync(
                It.IsAny<InitiateMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InitiateMultipartUploadResponse {UploadId = uploadId});

        s3.Setup(x => x.UploadPartAsync(It.IsAny<UploadPartRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UploadPartRequest, CancellationToken>((request, _) =>
            {
                if (request.InputStream is null)
                {
                    return;
                }

                var remaining = expectedObjectLength - capturedBody.Count;
                if (remaining <= 0)
                {
                    return;
                }

                var buffer = new byte[(int) Math.Min(remaining, int.MaxValue)];
                var read = 0;
                while (read < buffer.Length)
                {
                    var bytesRead = request.InputStream.Read(buffer, read, buffer.Length - read);
                    if (bytesRead == 0)
                    {
                        break;
                    }

                    read += bytesRead;
                }

                capturedBody.AddRange(buffer.AsSpan(0, read).ToArray());
            })
            .ReturnsAsync((UploadPartRequest request, CancellationToken _) => new UploadPartResponse
            {
                ETag = "\"test-etag\"",
                PartNumber = request.PartNumber
            });

        s3.Setup(x => x.CompleteMultipartUploadAsync(
                It.IsAny<CompleteMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CompleteMultipartUploadResponse());

        s3.Setup(x => x.AbortMultipartUploadAsync(
                It.IsAny<AbortMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AbortMultipartUploadResponse());

        return (s3, capturedBody);
    }

    private static Mock<IAmazonS3> CreateCopyS3Mock(long sourceSizeBytes)
    {
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        s3.Setup(x => x.GetObjectMetadataAsync("source", "source-key", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetObjectMetadataResponse {ContentLength = sourceSizeBytes});
        return s3;
    }

    [Fact]
    public async Task CopyAsync_AboveThreshold_CopiesByteRangesInParts_AndCompletesInOrder()
    {
        const long partSize = 5_242_880;
        const long size = partSize * 2 + 10;
        var s3 = CreateCopyS3Mock(size);
        var copied = new ConcurrentBag<CopyPartRequest>();
        CompleteMultipartUploadRequest? completed = null;
        s3.Setup(x => x.InitiateMultipartUploadAsync(
                It.Is<InitiateMultipartUploadRequest>(r => r.BucketName == "destination" && r.Key == "destination-key"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InitiateMultipartUploadResponse {UploadId = "copy-id"});
        s3.Setup(x => x.CopyPartAsync(It.IsAny<CopyPartRequest>(), It.IsAny<CancellationToken>()))
            .Callback<CopyPartRequest, CancellationToken>((request, _) => copied.Add(request))
            .ReturnsAsync((CopyPartRequest request, CancellationToken _) =>
                new CopyPartResponse {ETag = $"etag-{request.PartNumber}"});
        s3.Setup(x => x.CompleteMultipartUploadAsync(It.IsAny<CompleteMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()))
            .Callback<CompleteMultipartUploadRequest, CancellationToken>((request, _) => completed = request)
            .ReturnsAsync(new CompleteMultipartUploadResponse());

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object))
        {
            MultipartCopyThresholdBytes = partSize,
            MultipartCopyPartSizeBytes = partSize
        };
        await service.CopyAsync("source", "source-key", "destination", "destination-key",
            TestContext.Current.CancellationToken);

        var parts = copied.OrderBy(r => r.PartNumber).ToList();
        Assert.Equal([1, 2, 3], parts.Select(r => r.PartNumber ?? 0));
        Assert.Equal([0L, partSize, partSize * 2], parts.Select(r => r.FirstByte ?? -1));
        Assert.Equal([partSize - 1, partSize * 2 - 1, size - 1], parts.Select(r => r.LastByte ?? -1));
        Assert.All(parts, r =>
        {
            Assert.Equal("source", r.SourceBucket);
            Assert.Equal("source-key", r.SourceKey);
            Assert.Equal("copy-id", r.UploadId);
        });
        Assert.Equal("copy-id", completed!.UploadId);
        Assert.Equal(["etag-1", "etag-2", "etag-3"], completed.PartETags.Select(p => p.ETag));
        s3.Verify(x => x.CopyObjectAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CopyAsync_AtOrUnderThreshold_UsesOneCopyRequest()
    {
        var s3 = CreateCopyS3Mock(S3FileStorageService.MaxSingleCopySizeBytes);
        s3.Setup(x => x.CopyObjectAsync("source", "source-key", "destination", "destination-key",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CopyObjectResponse());

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));
        await service.CopyAsync("source", "source-key", "destination", "destination-key",
            TestContext.Current.CancellationToken);

        s3.VerifyAll();
    }

    [Fact]
    public async Task CopyAsync_WhenPartCopyFails_AbortsMultipartUpload()
    {
        const long partSize = 5_242_880;
        var s3 = CreateCopyS3Mock(partSize * 3);
        s3.Setup(x => x.InitiateMultipartUploadAsync(It.IsAny<InitiateMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InitiateMultipartUploadResponse {UploadId = "copy-id"});
        s3.Setup(x => x.CopyPartAsync(It.IsAny<CopyPartRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AmazonS3Exception("copy failed"));
        s3.Setup(x => x.AbortMultipartUploadAsync("destination", "destination-key", "copy-id",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AbortMultipartUploadResponse());

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object))
        {
            MultipartCopyThresholdBytes = partSize,
            MultipartCopyPartSizeBytes = partSize
        };

        await Assert.ThrowsAsync<AmazonS3Exception>(() => service.CopyAsync("source", "source-key", "destination",
            "destination-key", TestContext.Current.CancellationToken));

        s3.Verify(x => x.AbortMultipartUploadAsync("destination", "destination-key", "copy-id",
            It.IsAny<CancellationToken>()), Times.Once);
        s3.Verify(x => x.CompleteMultipartUploadAsync(It.IsAny<CompleteMultipartUploadRequest>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(6_000_000_000L, 536_870_912L)]
    // 5 TiB, the largest S3 object: 512 MiB parts would need over 10,000 of them.
    [InlineData(5_497_558_138_880L, 549_755_814L)]
    public void CopyPartSizeFor_StaysWithinPartLimit(long sizeBytes, long expectedPartSize)
    {
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));

        var partSize = service.CopyPartSizeFor(sizeBytes);

        Assert.Equal(expectedPartSize, partSize);
        Assert.True((sizeBytes + partSize - 1) / partSize <= 10_000);
    }

    /// <summary>
    ///     A real client, because signing happens offline in the SDK: nothing is sent, and the mock cannot sign.
    /// </summary>
    private static S3PresigningClient CreateSigningClient()
    {
        return new S3PresigningClient(new AmazonS3Client(new BasicAWSCredentials("test-access-key", "test-secret-key"),
            new AmazonS3Config
            {
                ServiceURL = "http://localhost:4566",
                ForcePathStyle = true,
                AuthenticationRegion = "us-east-1"
            }));
    }

    private static string SignedHeaders(string url)
    {
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query);
        return query["X-Amz-SignedHeaders"] ?? string.Empty;
    }

    [Fact]
    public async Task GetPresignedUploadUrlAsync_WithContentLength_SignsContentLengthHeader()
    {
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        using var service = new S3FileStorageService(s3.Object, CreateSigningClient());

        var url = await service.GetPresignedUploadUrlAsync("bucket", "key", TimeSpan.FromMinutes(5), 1234,
            TestContext.Current.CancellationToken);

        Assert.StartsWith("http://localhost:4566/bucket/key?", url, StringComparison.Ordinal);
        Assert.Contains("content-length", SignedHeaders(url).Split(';'));
    }

    [Fact]
    public async Task GetPresignedUploadUrlAsync_WithoutContentLength_DoesNotSignContentLength()
    {
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        using var service = new S3FileStorageService(s3.Object, CreateSigningClient());

        var url = await service.GetPresignedUploadUrlAsync("bucket", "key", TimeSpan.FromMinutes(5),
            TestContext.Current.CancellationToken);

        Assert.DoesNotContain("content-length", SignedHeaders(url).Split(';'));
    }

    [Fact]
    public async Task GetPresignedUploadUrlAsync_RejectsNegativeContentLength()
    {
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        using var service = new S3FileStorageService(s3.Object, CreateSigningClient());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.GetPresignedUploadUrlAsync("bucket",
            "key", TimeSpan.FromMinutes(5), -1, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ListMultipartUploadsAsync_FollowsMarkers_AndReturnsOldestFirst()
    {
        var older = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var newer = older.AddHours(1);
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        s3.SetupSequence(x => x.ListMultipartUploadsAsync(It.IsAny<ListMultipartUploadsRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListMultipartUploadsResponse
            {
                MultipartUploads = [new MultipartUpload {Key = "prefix/a", UploadId = "upload-a", Initiated = newer}],
                IsTruncated = true,
                NextKeyMarker = "prefix/a",
                NextUploadIdMarker = "upload-a"
            })
            .ReturnsAsync(new ListMultipartUploadsResponse
            {
                MultipartUploads = [new MultipartUpload {Key = "prefix/b", UploadId = "upload-b", Initiated = older}],
                IsTruncated = false
            });

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));
        var uploads = await service.ListMultipartUploadsAsync("bucket", "prefix/",
            TestContext.Current.CancellationToken);

        Assert.Equal(["upload-b", "upload-a"], uploads.Select(u => u.MultipartUploadId));
        Assert.Equal(["prefix/b", "prefix/a"], uploads.Select(u => u.ObjectKey));
        Assert.Equal(older, uploads[0].InitiatedAtUtc);
    }

    [Fact]
    public async Task ListMultipartUploadsAsync_PassesBucketPrefixAndMarkers()
    {
        var requests = new List<ListMultipartUploadsRequest>();
        var responses = new Queue<ListMultipartUploadsResponse>([
            new ListMultipartUploadsResponse
            {
                MultipartUploads = [],
                IsTruncated = true,
                NextKeyMarker = "next-key",
                NextUploadIdMarker = "next-upload"
            },
            new ListMultipartUploadsResponse {IsTruncated = false}
        ]);
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        s3.Setup(x => x.ListMultipartUploadsAsync(It.IsAny<ListMultipartUploadsRequest>(),
                It.IsAny<CancellationToken>()))
            .Callback<ListMultipartUploadsRequest, CancellationToken>((request, _) => requests.Add(request))
            .ReturnsAsync(() => responses.Dequeue());

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));
        var uploads = await service.ListMultipartUploadsAsync("bucket", "prefix/",
            TestContext.Current.CancellationToken);

        Assert.Empty(uploads);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, r =>
        {
            Assert.Equal("bucket", r.BucketName);
            Assert.Equal("prefix/", r.Prefix);
        });
        Assert.Null(requests[0].KeyMarker);
        Assert.Equal("next-key", requests[1].KeyMarker);
        Assert.Equal("next-upload", requests[1].UploadIdMarker);
    }

    [Fact]
    public async Task ReadAllBytesAsync_ReturnsWholeObject()
    {
        var payload = Encoding.UTF8.GetBytes(new string('p', 100_000) + "otato");
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        s3.Setup(x => x.GetObjectAsync("bucket", "key", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetObjectResponse {ResponseStream = new AsyncOnlyReadStream(payload, 4096)});

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));
        var bytes = await service.ReadAllBytesAsync("bucket", "key", TestContext.Current.CancellationToken);

        Assert.Equal(payload, bytes);
    }

    [Fact]
    public async Task OpenReadAsync_ReturnsObjectResponseStream()
    {
        var payload = Encoding.UTF8.GetBytes("potato");
        var s3 = new Mock<IAmazonS3>(MockBehavior.Strict);
        s3.Setup(x => x.GetObjectAsync("bucket", "key", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetObjectResponse {ResponseStream = new MemoryStream(payload)});

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));
        await using var stream = await service.OpenReadAsync("bucket", "key", TestContext.Current.CancellationToken);
        using var reader = new StreamReader(stream);

        Assert.Equal("potato", await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UploadAsync_AsyncOnlySourceStream_DeliversFullPayloadToS3()
    {
        var payload = Encoding.UTF8.GetBytes("This upload contains a potato.");
        await using var source = new AsyncOnlyReadStream(payload, 5);
        var (s3, capturedBody) = CreateCapturingS3Mock(payload.LongLength);

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));
        var result = await service.UploadAsync(
            "unverified-uploads",
            "upload-id/user-id",
            source,
            payload.LongLength,
            TestContext.Current.CancellationToken);

        Assert.Equal(0, source.SyncReadAttempts);
        Assert.Equal(payload, capturedBody.ToArray());
        Assert.Equal(Sha256Hex(payload), result.Sha256Checksum);
        s3.Verify(
            x => x.InitiateMultipartUploadAsync(
                It.Is<InitiateMultipartUploadRequest>(r =>
                    r.BucketName == "unverified-uploads" && r.Key == "upload-id/user-id"),
                It.IsAny<CancellationToken>()),
            Times.Once);
        s3.Verify(
            x => x.UploadPartAsync(It.IsAny<UploadPartRequest>(), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
        s3.Verify(
            x => x.CompleteMultipartUploadAsync(
                It.IsAny<CompleteMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task UploadAsync_LargeAsyncOnlyPayload_StillDeliversAllBytes()
    {
        var payload = Encoding.UTF8.GetBytes(new string('p', 12_000) + "otato");
        await using var source = new AsyncOnlyReadStream(payload, 256);
        var (s3, capturedBody) = CreateCapturingS3Mock(payload.LongLength);

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));
        var result = await service.UploadAsync(
            "unverified-uploads",
            "large-object",
            source,
            payload.LongLength,
            TestContext.Current.CancellationToken);

        Assert.Equal(payload, capturedBody.ToArray());
        Assert.Equal(Sha256Hex(payload), result.Sha256Checksum);
    }

    [Fact]
    public async Task UploadAsync_ThrowsWhenContentLengthMissingForNonSeekableStream()
    {
        var payload = Encoding.UTF8.GetBytes("potato");
        await using var source = new AsyncOnlyReadStream(payload);
        var (s3, _) = CreateCapturingS3Mock(payload.LongLength);

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.UploadAsync("bucket", "key", source, null,
                TestContext.Current.CancellationToken));

        Assert.Contains("Content length must be provided", exception.Message, StringComparison.Ordinal);
        s3.Verify(
            x => x.InitiateMultipartUploadAsync(
                It.IsAny<InitiateMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task UploadAsync_ThrowsWhenStreamEndsBeforeDeclaredContentLength()
    {
        var payload = Encoding.UTF8.GetBytes("partial");
        await using var source = new AsyncOnlyReadStream(payload);
        var (s3, _) = CreateCapturingS3Mock(payload.LongLength + 10);

        using var service = new S3FileStorageService(s3.Object, new S3PresigningClient(s3.Object));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UploadAsync("bucket", "key", source, payload.LongLength + 10,
                TestContext.Current.CancellationToken));

        Assert.Contains("Content-Length declared", exception.Message, StringComparison.Ordinal);
    }
}