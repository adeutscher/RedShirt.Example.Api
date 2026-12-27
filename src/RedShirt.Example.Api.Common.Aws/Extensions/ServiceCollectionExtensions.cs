using Amazon.Extensions.NETCore.Setup;
using Amazon.Runtime;
using Microsoft.Extensions.DependencyInjection;
using RedShirt.Example.Api.Common.Aws.Services.Resilience;

namespace RedShirt.Example.Api.Common.Aws.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    ///     Registers the shared AWS exception arbiter.
    /// </summary>
    public static IServiceCollection AddAwsResiliency(this IServiceCollection services)
    {
        return services
            .AddSingleton<IAwsExceptionArbiterService, AwsExceptionArbiterService>();
    }

    /// <summary>
    ///     Registers an AWS service client. When <c>AWS_SERVICE_URL</c> is set (for example a local stack), the client
    ///     sends its requests there and signs them for <c>AWS_REGION</c> (default <c>us-east-1</c>). Without the
    ///     signing region, the SDK cannot tell the region from a local URL, and a stack in another region rejects the
    ///     signature.
    /// </summary>
    public static IServiceCollection AddAwsServiceWithLocalSupport<TService>(this IServiceCollection services)
        where TService : IAmazonService
    {
        var url = Environment.GetEnvironmentVariable("AWS_SERVICE_URL");
        if (string.IsNullOrWhiteSpace(url))
        {
            return services
                .AddAWSService<TService>();
        }

        /*
         * Note: Not needed here, but S3 needs a special carve-out for AmazonS3Config.ForcePathStyle
         *           in order to avoid DNS troubles
         */

        Console.WriteLine($"Using AWS service URL: {url}");

        return services.AddAWSService<TService>(new AWSOptions
        {
            DefaultClientConfig =
            {
                ServiceURL = url,
                AuthenticationRegion = Environment.GetEnvironmentVariable("AWS_REGION") ?? "us-east-1"
            }
        });
    }
}