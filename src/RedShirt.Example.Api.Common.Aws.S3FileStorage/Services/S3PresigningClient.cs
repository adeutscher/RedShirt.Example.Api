using Amazon.S3;

namespace RedShirt.Example.Api.Common.Aws.S3FileStorage.Services;

/// <summary>
///     The S3 client used only to sign URLs. Signing happens offline and the signature covers the host, so a URL signed
///     with the service client's internal address (for example <c>http://ministack:4566</c> inside the Compose network)
///     would not work for a client outside that network. This client can carry the address clients reach instead.
/// </summary>
internal sealed class S3PresigningClient(IAmazonS3 client)
{
    public IAmazonS3 Client { get; } = client;
}
