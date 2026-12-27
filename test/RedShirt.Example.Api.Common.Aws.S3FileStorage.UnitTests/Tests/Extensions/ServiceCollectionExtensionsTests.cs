using Amazon.S3;
using Microsoft.Extensions.DependencyInjection;
using S3Extensions = RedShirt.Example.Api.Common.Aws.S3FileStorage.Extensions.ServiceCollectionExtensions;

namespace RedShirt.Example.Api.Common.Aws.S3FileStorage.UnitTests.Tests.Extensions;

/// <summary>
///     These tests set process environment variables, so they run in one collection that no other test shares.
/// </summary>
[Collection(nameof(ServiceCollectionExtensionsTests))]
[CollectionDefinition(nameof(ServiceCollectionExtensionsTests), DisableParallelization = true)]
public class ServiceCollectionExtensionsTests
{
    private static readonly string[] Variables =
        [
            "AWS_S3_SERVICE_URL", "AWS_SERVICE_URL", "AWS_S3_PUBLIC_URL", "AWS_REGION", "AWS_ACCESS_KEY_ID",
            "AWS_SECRET_ACCESS_KEY"
        ];

    private static void WithEnvironment(Dictionary<string, string?> values, Action callback)
    {
        var previous = Variables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var name in Variables)
            {
                Environment.SetEnvironmentVariable(name, values.GetValueOrDefault(name));
            }

            callback();
        }
        finally
        {
            foreach (var (name, value) in previous)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    [Fact]
    public void ResolveServiceUrl_FallsBackToSharedServiceUrl()
    {
        WithEnvironment(new Dictionary<string, string?> {["AWS_SERVICE_URL"] = "http://shared:4566"},
            () => Assert.Equal("http://shared:4566", S3Extensions.ResolveServiceUrl()));
    }

    [Fact]
    public void ResolveServiceUrl_IsNull_WhenNeitherIsSet()
    {
        WithEnvironment(new Dictionary<string, string?> {["AWS_S3_SERVICE_URL"] = " "},
            () => Assert.Null(S3Extensions.ResolveServiceUrl()));
    }

    [Fact]
    public void ResolveServiceUrl_PrefersS3ServiceUrl()
    {
        WithEnvironment(new Dictionary<string, string?>
            {
                ["AWS_S3_SERVICE_URL"] = "http://s3-only:8333",
                ["AWS_SERVICE_URL"] = "http://shared:4566"
            },
            () => Assert.Equal("http://s3-only:8333", S3Extensions.ResolveServiceUrl()));
    }

    [Fact]
    public void AddS3FileStorage_WithS3ServiceUrl_UsesPathStyleClientForThatEndpoint()
    {
        WithEnvironment(new Dictionary<string, string?>
            {
                ["AWS_S3_SERVICE_URL"] = "http://s3-only:8333",
                ["AWS_SERVICE_URL"] = "http://shared:4566",
                ["AWS_REGION"] = "ca-central-1",
                ["AWS_ACCESS_KEY_ID"] = "test-access-key",
                ["AWS_SECRET_ACCESS_KEY"] = "test-secret-key"
            },
            () =>
            {
                using var provider = S3Extensions.AddS3FileStorage(new ServiceCollection()).BuildServiceProvider();
                var config = provider.GetRequiredService<IAmazonS3>().Config;

                Assert.StartsWith("http://s3-only:8333", config.ServiceURL, StringComparison.Ordinal);
                Assert.True(((AmazonS3Config) config).ForcePathStyle);
                Assert.Equal("ca-central-1", config.AuthenticationRegion);
            });
    }
}
