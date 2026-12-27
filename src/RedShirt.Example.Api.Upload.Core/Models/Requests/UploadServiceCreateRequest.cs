namespace RedShirt.Example.Api.Upload.Core.Models.Requests;

public sealed class UploadServiceCreateRequest
{
    public required string FileName { get; init; }
    public required string UploadedByUserId { get; init; }
    public required string UploadedByUsername { get; init; }
    public required string UploaderIpAddress { get; init; }
    public required long FileSizeBytes { get; init; }
    public required string Sha256Checksum { get; init; }
    public required string IdempotencyKey { get; init; }
}