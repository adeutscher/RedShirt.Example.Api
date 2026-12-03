using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RedShirt.Example.Api.BackgroundJobs.Cleanup.Configuration;
using RedShirt.Example.Api.BackgroundJobs.Cleanup.Services;
using RedShirt.Example.Api.Upload.Core.Configuration;

namespace RedShirt.Example.Api.BackgroundJobs.Cleanup.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    ///     Adds the hosted service that deletes old finished jobs from the BackgroundJob table. It does nothing unless
    ///     <c>BACKGROUND_JOBS__CLEANUP_ENABLED=true</c>, and then it requires <c>BACKGROUND_JOBS__CLEANUP_RETENTION_DAYS</c>
    ///     (checked at startup). The host must also register the API Core CQRS handlers.
    /// </summary>
    public static IServiceCollection AddBackgroundJobCleanup(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<BackgroundJobCleanupOptions>()
            .Bind(configuration.GetSection(BackgroundJobCleanupOptions.ConfigurationSectionName))
            .Validate(options => !options.CleanupEnabled || options.CleanupRetentionDays is >= 1,
                "BACKGROUND_JOBS__CLEANUP_RETENTION_DAYS must be set to at least 1 when background job cleanup is enabled.")
            .ValidateOnStart();
        return services.AddHostedService<BackgroundJobCleanupHostedService>();
    }

    /// <summary>
    ///     Adds the hosted service that expires uploads left uploading past <c>UPLOADS__ABANDONED_UPLOAD_EXPIRY_HOURS</c>
    ///     (default 24). It does nothing unless <c>UPLOADS__CLEANUP_ENABLED=true</c>, and the expiry is checked at
    ///     startup. The host must also register uploads and the API Core CQRS handlers.
    /// </summary>
    public static IServiceCollection AddUploadCleanup(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<UploadCleanupOptions>()
            .Bind(configuration.GetSection(UploadCleanupOptions.ConfigurationSectionName))
            .Validate<IOptions<UploadOptions>>(
                (options, uploadOptions) => !options.CleanupEnabled || IsExpiryValid(options, uploadOptions.Value),
                "UPLOADS__ABANDONED_UPLOAD_EXPIRY_HOURS must be at least 1, and longer than " +
                "UPLOADS__UPLOAD_URL_LIFETIME_MINUTES, when upload cleanup is enabled.")
            .ValidateOnStart();
        return services.AddHostedService<UploadCleanupHostedService>();
    }

    internal static bool IsExpiryValid(UploadCleanupOptions options, UploadOptions uploadOptions)
    {
        return options.AbandonedUploadExpiryHours >= 1
               && TimeSpan.FromHours(options.AbandonedUploadExpiryHours)
               > TimeSpan.FromMinutes(uploadOptions.UploadUrlLifetimeMinutes);
    }
}
