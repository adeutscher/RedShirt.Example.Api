using Amazon.S3;
using Microsoft.Extensions.DependencyInjection;
using RedShirt.Example.Api.Common.Aws.S3FileStorage.Services;
using RedShirt.Example.Api.Common.FileStorage.Services;

namespace RedShirt.Example.Api.Common.Aws.S3FileStorage.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    ///     The S3 endpoint override, or null to use AWS. <c>AWS_S3_SERVICE_URL</c> points S3 alone at its own store (for
    ///     example SeaweedFS), while <c>AWS_SERVICE_URL</c> keeps serving every other AWS client. Without it, S3 uses
    ///     <c>AWS_SERVICE_URL</c> like the other clients.
    /// </summary>
    internal static string? ResolveServiceUrl()
    {
        var url = Environment.GetEnvironmentVariable("AWS_S3_SERVICE_URL");
        if (string.IsNullOrWhiteSpace(url))
        {
            url = Environment.GetEnvironmentVariable("AWS_SERVICE_URL");
        }

        return string.IsNullOrWhiteSpace(url) ? null : url;
    }

    private static IServiceCollection AddAwsS3WithLocalSupport(this IServiceCollection services)
    {
        var url = ResolveServiceUrl();
        if (string.IsNullOrWhiteSpace(url))
        {
            return services.AddAWSService<IAmazonS3>();
        }

        Console.WriteLine($"Using S3 service URL: {url}");

        // S3 needs a special config carve-out
        var s3Config = new AmazonS3Config
        {
            ServiceURL = url,
            // Force path style, as opposed to a DNS-based name
            ForcePathStyle = true,
            AuthenticationRegion = Environment.GetEnvironmentVariable("AWS_REGION") ?? "us-east-1"
        };

        // Credentials come from the SDK's default chain (AWS_ACCESS_KEY_ID / AWS_SECRET_ACCESS_KEY, profile, etc), like
        // every other AWS client here. There is deliberately no hardcoded fallback: a missing credential fails loudly
        // instead of silently signing requests with a made-up key.
        return services.AddSingleton<IAmazonS3>(_ => new AmazonS3Client(s3Config));
    }

    public static IServiceCollection AddS3FileStorage(this IServiceCollection services)
    {
        return services
            .AddAwsS3WithLocalSupport()
            .AddSingleton(provider =>
            {
                // AWS_S3_PUBLIC_URL is the storage address that API clients can reach, such as http://localhost:4566 for
                // the local stack while the API runs inside the Compose network. Without it, URLs are signed with the
                // service client.
                var publicUrl = Environment.GetEnvironmentVariable("AWS_S3_PUBLIC_URL");
                if (string.IsNullOrWhiteSpace(publicUrl))
                {
                    return new S3PresigningClient(provider.GetRequiredService<IAmazonS3>());
                }

                Console.WriteLine($"Signing S3 URLs for: {publicUrl}");
                var config = new AmazonS3Config
                {
                    ServiceURL = publicUrl,
                    ForcePathStyle = true,
                    AuthenticationRegion = Environment.GetEnvironmentVariable("AWS_REGION") ?? "us-east-1"
                };
                // The default credential chain, as for the service client: no hardcoded fallback.
                return new S3PresigningClient(new AmazonS3Client(config));
            })
            .AddSingleton<IFileStorageService, S3FileStorageService>();
    }
}