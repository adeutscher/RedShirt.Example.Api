using RedShirt.Example.Api.Common.Aws.S3FileStorage.IntegrationTests.Support;
using RedShirt.Example.Api.Common.Aws.S3FileStorage.Services;
using RedShirt.Example.Api.Common.FileStorage.Services;

namespace RedShirt.Example.Api.Common.Aws.S3FileStorage.IntegrationTests.Tests.Services;

/// <summary>
///     Sends bytes to presigned URLs over plain HTTP, as an API client would, and checks what storage ends up holding.
/// </summary>
public class S3FileStoragePresignedUploadIntegrationTests
{
    private const string Bucket = MinistackTestEnvironment.IntegrationBucketName;

    // S3's smallest part, except the last.
    private const int PartSize = 5_242_880;

    private static readonly HttpClient Http = new();

    private static async Task PutAsync(string url, byte[] payload, int offset, int count)
    {
        using var content = new ByteArrayContent(payload, offset, count);
        using var response = await Http.PutAsync(url, content, TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"PUT answered {(int) response.StatusCode}.");
    }

    private static async Task<byte[]> ReadAsync(IFileStorageService service, string objectKey)
    {
        await using var stream = await service.OpenReadAsync(Bucket, objectKey, TestContext.Current.CancellationToken);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, TestContext.Current.CancellationToken);
        return buffer.ToArray();
    }

    [Fact]
    public async Task PresignedUploadUrl_TakesWholeObject()
    {
        var environment = await MinistackTestEnvironment.TryCreateAsync(TestContext.Current.CancellationToken);
        MinistackTestEnvironment.SkipUnlessAvailable(environment);
        var (_, service) = environment!.Value;
        var objectKey = $"integration-tests/{Guid.NewGuid():N}";
        var payload = "A presigned potato."u8.ToArray();

        try
        {
            Assert.Null(await service.GetObjectSizeAsync(Bucket, objectKey, TestContext.Current.CancellationToken));

            var url = await service.GetPresignedUploadUrlAsync(Bucket, objectKey, TimeSpan.FromMinutes(5),
                TestContext.Current.CancellationToken);
            await PutAsync(url, payload, 0, payload.Length);

            Assert.Equal(payload.Length,
                await service.GetObjectSizeAsync(Bucket, objectKey, TestContext.Current.CancellationToken));
            Assert.Equal(payload, await ReadAsync(service, objectKey));
        }
        finally
        {
            await service.DeleteAsync(Bucket, objectKey, CancellationToken.None);
        }
    }

    [Fact]
    public async Task PresignedPartUrls_TakePartsOutOfOrder_AndCompleteJoinsThem()
    {
        var environment = await MinistackTestEnvironment.TryCreateAsync(TestContext.Current.CancellationToken);
        MinistackTestEnvironment.SkipUnlessAvailable(environment);
        var (_, service) = environment!.Value;
        var objectKey = $"integration-tests/{Guid.NewGuid():N}";
        var payload = new byte[PartSize + 1000];
        Random.Shared.NextBytes(payload);

        var multipartUploadId = await service.StartMultipartUploadAsync(Bucket, objectKey,
            TestContext.Current.CancellationToken);
        try
        {
            var validity = TimeSpan.FromMinutes(5);
            var url2 = await service.GetPresignedPartUploadUrlAsync(Bucket, objectKey, multipartUploadId, 2,
                validity, TestContext.Current.CancellationToken);
            await PutAsync(url2, payload, PartSize, 1000);

            var partial = await service.ListPartsAsync(Bucket, objectKey, multipartUploadId,
                TestContext.Current.CancellationToken);
            Assert.Equal([2], partial!.Select(p => p.PartNumber));

            var url1 = await service.GetPresignedPartUploadUrlAsync(Bucket, objectKey, multipartUploadId, 1,
                validity, TestContext.Current.CancellationToken);
            await PutAsync(url1, payload, 0, PartSize);

            var parts = await service.ListPartsAsync(Bucket, objectKey, multipartUploadId,
                TestContext.Current.CancellationToken);
            Assert.Equal([(1, (long) PartSize), (2, 1000L)],
                parts!.OrderBy(p => p.PartNumber).Select(p => (p.PartNumber, p.SizeBytes)));

            await service.CompleteMultipartUploadAsync(Bucket, objectKey, multipartUploadId, parts!,
                TestContext.Current.CancellationToken);

            Assert.Null(await service.ListPartsAsync(Bucket, objectKey, multipartUploadId,
                TestContext.Current.CancellationToken));
            Assert.Equal(payload.Length,
                await service.GetObjectSizeAsync(Bucket, objectKey, TestContext.Current.CancellationToken));
            Assert.Equal(payload, await ReadAsync(service, objectKey));
        }
        finally
        {
            await service.AbortMultipartUploadAsync(Bucket, objectKey, multipartUploadId, CancellationToken.None);
            await service.DeleteAsync(Bucket, objectKey, CancellationToken.None);
        }
    }

    [Fact]
    public async Task AbortMultipartUpload_RemovesParts_AndIsSafeToRepeat()
    {
        var environment = await MinistackTestEnvironment.TryCreateAsync(TestContext.Current.CancellationToken);
        MinistackTestEnvironment.SkipUnlessAvailable(environment);
        var (_, service) = environment!.Value;
        var objectKey = $"integration-tests/{Guid.NewGuid():N}";
        var payload = new byte[100];

        var multipartUploadId = await service.StartMultipartUploadAsync(Bucket, objectKey,
            TestContext.Current.CancellationToken);
        var url = await service.GetPresignedPartUploadUrlAsync(Bucket, objectKey, multipartUploadId, 1,
            TimeSpan.FromMinutes(5), TestContext.Current.CancellationToken);
        await PutAsync(url, payload, 0, payload.Length);

        await service.AbortMultipartUploadAsync(Bucket, objectKey, multipartUploadId,
            TestContext.Current.CancellationToken);
        await service.AbortMultipartUploadAsync(Bucket, objectKey, multipartUploadId,
            TestContext.Current.CancellationToken);

        Assert.Null(await service.ListPartsAsync(Bucket, objectKey, multipartUploadId,
            TestContext.Current.CancellationToken));
        Assert.Null(await service.GetObjectSizeAsync(Bucket, objectKey, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CopyAsync_AboveThreshold_CopiesInPartsInsideStorage()
    {
        var environment = await MinistackTestEnvironment.TryCreateAsync(TestContext.Current.CancellationToken);
        MinistackTestEnvironment.SkipUnlessAvailable(environment);
        var (client, _) = environment!.Value;
        // The real threshold is 5 GiB. Lowered here so that a small object takes the multipart path.
        using var service = new S3FileStorageService(client, new S3PresigningClient(client))
        {
            MultipartCopyThresholdBytes = PartSize,
            MultipartCopyPartSizeBytes = PartSize
        };
        var sourceKey = $"integration-tests/{Guid.NewGuid():N}";
        var destinationKey = $"integration-tests/{Guid.NewGuid():N}";
        var payload = new byte[PartSize * 2 + 1234];
        Random.Shared.NextBytes(payload);

        try
        {
            var url = await service.GetPresignedUploadUrlAsync(Bucket, sourceKey, TimeSpan.FromMinutes(5),
                TestContext.Current.CancellationToken);
            await PutAsync(url, payload, 0, payload.Length);

            await service.CopyAsync(Bucket, sourceKey, Bucket, destinationKey, TestContext.Current.CancellationToken);

            Assert.Equal(payload, await ReadAsync(service, destinationKey));
        }
        finally
        {
            await service.DeleteAsync(Bucket, sourceKey, CancellationToken.None);
            await service.DeleteAsync(Bucket, destinationKey, CancellationToken.None);
        }
    }
}
