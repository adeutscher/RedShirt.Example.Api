using Moq;
using RedShirt.Example.Api.Core.Cqrs;
using RedShirt.Example.Api.Core.UseCases.Upload.Commands.Expire;
using RedShirt.Example.Api.Upload.Core.Models;
using RedShirt.Example.Api.Upload.Core.Models.Responses;
using RedShirt.Example.Api.Upload.Core.Services;

namespace RedShirt.Example.Api.Core.UnitTests.Tests.UseCases.Upload.Commands.Expire;

public class ExpireUploadCommandTests
{
    [Fact]
    public async Task Handle_ValidatesCommand_AndExpiresUpload()
    {
        var uploadId = Guid.NewGuid();
        var cutoff = DateTime.UtcNow.AddHours(-24);
        var summary = new UploadSummaryModel
        {
            Id = uploadId,
            DateCreatedUtc = DateTime.UtcNow,
            DateUpdatedUtc = DateTime.UtcNow,
            UploadedByUserId = "user-id",
            State = UploadState.Expired,
            FileName = "document.txt",
            IsValidated = false,
            IsRejected = false
        };
        var uploadService = new Mock<IUploadService>();
        uploadService
            .Setup(x => x.ExpireAsync(uploadId, cutoff, It.IsAny<CancellationToken>()))
            .ReturnsAsync(summary);
        var validator = new Mock<ICoreRequestValidator>();
        var handler = new ExpireUploadCommandHandler(uploadService.Object, validator.Object);
        var command = new ExpireUploadCommand(uploadId, cutoff);

        var result = await handler.Handle(command, TestContext.Current.CancellationToken);

        Assert.Same(summary, result);
        validator.Verify(x => x.ValidateAsync(command, TestContext.Current.CancellationToken), Times.Once);
    }

    [Fact]
    public async Task Validate_Fails_ForEmptyUploadId()
    {
        var result = await new ExpireUploadCommandValidator().ValidateAsync(
            new ExpireUploadCommand(Guid.Empty, DateTime.UtcNow),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Validate_Fails_ForMissingCutoff()
    {
        var result = await new ExpireUploadCommandValidator().ValidateAsync(
            new ExpireUploadCommand(Guid.NewGuid(), default),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
    }
}
