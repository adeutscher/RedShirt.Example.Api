using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.BackgroundJobs.Cleanup.Configuration;
using RedShirt.Example.Api.BackgroundJobs.Cleanup.Extensions;
using RedShirt.Example.Api.Upload.Core.Configuration;

namespace RedShirt.Example.Api.BackgroundJobs.Cleanup.UnitTests.Tests.Extensions;

public class ServiceCollectionExtensionsTests
{
    private static BackgroundJobCleanupOptions GetOptions(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var provider = new ServiceCollection()
            .AddBackgroundJobCleanup(configuration)
            .BuildServiceProvider();
        return provider.GetRequiredService<IOptions<BackgroundJobCleanupOptions>>().Value;
    }

    [Fact]
    public void AddBackgroundJobCleanup_BindsSettings()
    {
        var options = GetOptions(new Dictionary<string, string?>
        {
            ["BackgroundJobs:CleanupEnabled"] = "true",
            ["BackgroundJobs:CleanupRetentionDays"] = "14"
        });

        Assert.True(options.CleanupEnabled);
        Assert.Equal(14, options.CleanupRetentionDays);
    }

    [Fact]
    public void AddBackgroundJobCleanup_IsDisabledByDefault_AndNeedsNoRetention()
    {
        var options = GetOptions([]);

        Assert.False(options.CleanupEnabled);
        Assert.Null(options.CleanupRetentionDays);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("-1")]
    public void AddBackgroundJobCleanup_WhenEnabled_RequiresRetentionOfAtLeastOneDay(string? retentionDays)
    {
        Assert.Throws<OptionsValidationException>(() => GetOptions(new Dictionary<string, string?>
        {
            ["BackgroundJobs:CleanupEnabled"] = "true",
            ["BackgroundJobs:CleanupRetentionDays"] = retentionDays
        }));
    }

    private static UploadCleanupOptions GetUploadCleanupOptions(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var provider = new ServiceCollection()
            .Configure<UploadOptions>(configuration.GetSection(UploadOptions.ConfigurationSectionName))
            .AddUploadCleanup(configuration)
            .BuildServiceProvider();
        return provider.GetRequiredService<IOptions<UploadCleanupOptions>>().Value;
    }

    [Fact]
    public void AddUploadCleanup_BindsSettings()
    {
        var options = GetUploadCleanupOptions(new Dictionary<string, string?>
        {
            ["Uploads:CleanupEnabled"] = "true",
            ["Uploads:AbandonedUploadExpiryHours"] = "6"
        });

        Assert.True(options.CleanupEnabled);
        Assert.Equal(6, options.AbandonedUploadExpiryHours);
    }

    [Fact]
    public void AddUploadCleanup_IsDisabledByDefault_WithADayOfExpiry()
    {
        var options = GetUploadCleanupOptions([]);

        Assert.False(options.CleanupEnabled);
        Assert.Equal(24, options.AbandonedUploadExpiryHours);
    }

    [Theory]
    [InlineData("0", null)]
    [InlineData("-1", null)]
    // Not longer than the upload URLs last.
    [InlineData("1", "60")]
    [InlineData("1", "90")]
    public void AddUploadCleanup_WhenEnabled_RejectsTooShortExpiry(string expiryHours, string? urlLifetimeMinutes)
    {
        Assert.Throws<OptionsValidationException>(() => GetUploadCleanupOptions(new Dictionary<string, string?>
        {
            ["Uploads:CleanupEnabled"] = "true",
            ["Uploads:AbandonedUploadExpiryHours"] = expiryHours,
            ["Uploads:UploadUrlLifetimeMinutes"] = urlLifetimeMinutes
        }));
    }

    [Fact]
    public void AddUploadCleanup_WhenDisabled_IgnoresExpiry()
    {
        var options = GetUploadCleanupOptions(new Dictionary<string, string?>
        {
            ["Uploads:AbandonedUploadExpiryHours"] = "0"
        });

        Assert.False(options.CleanupEnabled);
    }
}
