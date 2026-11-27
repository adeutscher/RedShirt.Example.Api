using Moq;
using RedShirt.Example.Api.Core.Cqrs;
using RedShirt.Example.Api.Core.UseCases.Upload.Commands.Complete;
using RedShirt.Example.Api.Upload.Core.Models;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;

namespace RedShirt.Example.Api.Core.UnitTests.Tests.UseCases.Upload.Commands.Complete;

public class CompleteUploadCommandTests
{
    [Fact]
    public async Task Handle_ValidatesCommand_AndCompletesUpload()
    {
        var uploadId = Guid.NewGuid();
        var summary = new UploadSummaryModel
        {
            Id = uploadId,
            DateCreatedUtc = DateTime.UtcNow,
            DateUpdatedUtc = DateTime.UtcNow,
            UploadedByUserId = "user-id",
            State = UploadState.NotValidated,
            FileName = "document.txt",
            IsValidated = false,
            IsRejected = false
        };
        var uploadService = new Mock<IUploadService>();
        uploadService
            .Setup(x => x.CompleteAsync(uploadId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(summary);
        var validator = new Mock<ICoreRequestValidator>();
        var handler = new CompleteUploadCommandHandler(uploadService.Object, validator.Object);
        var command = new CompleteUploadCommand(uploadId);

        var result = await handler.Handle(command, TestContext.Current.CancellationToken);

        Assert.Same(summary, result);
        validator.Verify(x => x.ValidateAsync(command, TestContext.Current.CancellationToken), Times.Once);
    }

    [Fact]
    public async Task Validate_Fails_ForEmptyUploadId()
    {
        var result = await new CompleteUploadCommandValidator().ValidateAsync(
            new CompleteUploadCommand(Guid.Empty),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
    }
}
