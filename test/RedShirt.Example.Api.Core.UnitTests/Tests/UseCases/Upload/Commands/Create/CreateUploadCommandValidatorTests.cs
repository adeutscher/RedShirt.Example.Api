using RedShirt.Example.Api.Core.UseCases.Upload.Commands.Create;
using RedShirt.Example.Api.Upload.Core.Validation;

namespace RedShirt.Example.Api.Core.UnitTests.Tests.UseCases.Upload.Commands.Create;

public class CreateUploadCommandValidatorTests
{
    private readonly CreateUploadCommandValidator _validator = new();

    private const string Checksum = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static CreateUploadCommand CreateCommand(string fileName, long fileSizeBytes = 1024,
        string sha256Checksum = Checksum)
    {
        return new CreateUploadCommand(
            fileName,
            fileSizeBytes,
            sha256Checksum,
            "user-id",
            "user",
            "203.0.113.10",
            "idem-key");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Validate_Fails_ForNonPositiveFileSize(long fileSizeBytes)
    {
        var result = await _validator.ValidateAsync(
            CreateCommand("document.txt", fileSizeBytes),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc123")]
    [InlineData("zz23456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public async Task Validate_Fails_ForMissingOrMalformedChecksum(string sha256Checksum)
    {
        var result = await _validator.ValidateAsync(
            CreateCommand("document.txt", sha256Checksum: sha256Checksum),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("../secrets.txt")]
    [InlineData("bad name.txt")]
    public async Task Validate_Fails_ForNonPosixCompliantFileName(string fileName)
    {
        var result = await _validator.ValidateAsync(
            CreateCommand(fileName),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.ErrorMessage == PosixFileName.InvalidMessage);
    }

    [Fact]
    public async Task Validate_Fails_WhenFileNameIsEmpty()
    {
        var result = await _validator.ValidateAsync(
            CreateCommand(""),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Validate_Succeeds_ForPosixCompliantFileName()
    {
        var result = await _validator.ValidateAsync(
            CreateCommand("document.txt"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
    }
}