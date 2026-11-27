using Moq;
using RedShirt.Example.Api.Core.Cqrs;
using RedShirt.Example.Api.Core.UseCases.Upload.Commands.CreateLinks;
using RedShirt.Example.Api.Upload.Core.Models.Requests;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;

namespace RedShirt.Example.Api.Core.UnitTests.Tests.UseCases.Upload.Commands.CreateLinks;

public class CreateUploadLinksCommandTests
{
    private readonly CreateUploadLinksCommandValidator _validator = new();

    [Fact]
    public async Task Handle_ValidatesCommand_AndPassesPartNumbers()
    {
        var uploadId = Guid.NewGuid();
        IReadOnlyList<UploadPartLinkModel> links =
        [
            new UploadPartLinkModel
            {
                PartNumber = 2,
                OffsetBytes = 10,
                SizeBytes = 10,
                UploadUrl = "http://storage.test/part-2",
                ExpiresAtUtc = DateTime.UtcNow
            }
        ];
        UploadServiceUploadLinksRequest? capturedRequest = null;
        var uploadService = new Mock<IUploadService>();
        uploadService
            .Setup(x => x.GetUploadLinksAsync(It.IsAny<UploadServiceUploadLinksRequest>(),
                It.IsAny<CancellationToken>()))
            .Callback<UploadServiceUploadLinksRequest, CancellationToken>((request, _) => capturedRequest = request)
            .ReturnsAsync(links);
        var validator = new Mock<ICoreRequestValidator>();
        var handler = new CreateUploadLinksCommandHandler(uploadService.Object, validator.Object);
        var command = new CreateUploadLinksCommand(uploadId, [2]);

        var result = await handler.Handle(command, TestContext.Current.CancellationToken);

        Assert.Same(links, result);
        Assert.Equal(uploadId, capturedRequest!.UploadId);
        Assert.Equal([2], capturedRequest.PartNumbers);
        validator.Verify(x => x.ValidateAsync(command, TestContext.Current.CancellationToken), Times.Once);
    }

    [Fact]
    public async Task Validate_Fails_ForEmptyUploadId()
    {
        var result = await _validator.ValidateAsync(
            new CreateUploadLinksCommand(Guid.Empty, []),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(10_001)]
    public async Task Validate_Fails_ForPartNumberOutOfRange(int partNumber)
    {
        var result = await _validator.ValidateAsync(
            new CreateUploadLinksCommand(Guid.NewGuid(), [1, partNumber]),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Validate_Succeeds_ForNoPartNumbers()
    {
        var result = await _validator.ValidateAsync(
            new CreateUploadLinksCommand(Guid.NewGuid(), []),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
    }
}
