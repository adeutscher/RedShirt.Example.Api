namespace RedShirt.Example.Api.Common.Infisical.SecretManager.Models;

/// <summary>
///     Settings bound from <c>Common:Secrets:Infisical</c>.
/// </summary>
public sealed class InfisicalConfigurationModel
{
    public const string DefaultSiteUrl = "https://app.infisical.com";

    /// <summary>
    ///     Infisical instance. Defaults to Infisical Cloud (US). Use <c>https://eu.infisical.com</c> for the EU
    ///     region, or the address of a self-hosted instance.
    /// </summary>
    public string? SiteUrl { get; init; }

    /// <summary>
    ///     Infisical project ID (shown in project settings).
    /// </summary>
    public string? ProjectId { get; init; }

    /// <summary>
    ///     Environment slug, such as <c>dev</c>, <c>staging</c> or <c>prod</c>.
    /// </summary>
    public string? Environment { get; init; }

    /// <summary>
    ///     Folder that relative keys are read from. Defaults to the root folder, <c>/</c>.
    /// </summary>
    public string? SecretPath { get; init; }

    /// <summary>
    ///     Universal Auth client ID of the machine identity.
    /// </summary>
    public string? ClientId { get; init; }

    /// <summary>
    ///     Universal Auth client secret of the machine identity.
    /// </summary>
    public string? ClientSecret { get; init; }

    /// <summary>
    ///     Resolve <c>${...}</c> references inside secret values. Defaults to <c>true</c>.
    /// </summary>
    public bool ExpandSecretReferences { get; init; } = true;

    /// <summary>
    ///     Also find secrets imported into the folder from other folders or environments. Defaults to <c>true</c>.
    /// </summary>
    public bool IncludeImports { get; init; } = true;

    /// <summary>
    ///     Optional timeout for each Infisical HTTP request, in seconds. Leave unset for the HttpClient default.
    /// </summary>
    public int? TimeoutSeconds { get; init; }

    public Uri EffectiveSiteUri
    {
        get
        {
            var url = string.IsNullOrWhiteSpace(SiteUrl) ? DefaultSiteUrl : SiteUrl.Trim();
            // Requests use relative paths such as "api/v3/...", which need a trailing slash on the base address.
            return new Uri(url.EndsWith('/') ? url : url + "/", UriKind.Absolute);
        }
    }

    public string EffectiveSecretPath => InfisicalSecretReference.NormalizeFolder(SecretPath);

    internal static bool HasValidSiteUrl(InfisicalConfigurationModel model)
    {
        var url = string.IsNullOrWhiteSpace(model.SiteUrl) ? DefaultSiteUrl : model.SiteUrl.Trim();
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
    }

    internal static bool HasRequiredValues(InfisicalConfigurationModel model)
    {
        return !string.IsNullOrWhiteSpace(model.ProjectId)
               && !string.IsNullOrWhiteSpace(model.Environment)
               && !string.IsNullOrWhiteSpace(model.ClientId)
               && !string.IsNullOrWhiteSpace(model.ClientSecret);
    }

    internal static bool HasValidSecretPath(InfisicalConfigurationModel model)
    {
        return InfisicalSecretReference.IsValidFolder(model.SecretPath);
    }

    internal static bool HasValidTimeout(InfisicalConfigurationModel model)
    {
        return model.TimeoutSeconds is null or > 0;
    }
}
