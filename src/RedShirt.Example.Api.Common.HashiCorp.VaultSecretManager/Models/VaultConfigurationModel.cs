namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;

/// <summary>
///     Settings bound from <c>Common:Secrets:Vault</c>.
/// </summary>
public sealed class VaultConfigurationModel
{
    public const string DefaultKeyValueMountPoint = "secret";
    public const string DefaultAppRoleMountPoint = "approle";
    public const string DefaultFieldName = "value";

    /// <summary>
    ///     Vault server address, including scheme and port. For example <c>https://vault.example.com:8200</c>.
    /// </summary>
    public string? Address { get; init; }

    /// <summary>
    ///     Optional Vault Enterprise / HCP Vault namespace.
    /// </summary>
    public string? Namespace { get; init; }

    /// <summary>
    ///     How to authenticate. Defaults to <see cref="VaultAuthMethod.Token" />.
    /// </summary>
    public VaultAuthMethod AuthMethod { get; init; } = VaultAuthMethod.Token;

    /// <summary>
    ///     Vault token, used when <see cref="AuthMethod" /> is <see cref="VaultAuthMethod.Token" />.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>
    ///     AppRole role ID, used when <see cref="AuthMethod" /> is <see cref="VaultAuthMethod.AppRole" />.
    /// </summary>
    public string? AppRoleRoleId { get; init; }

    /// <summary>
    ///     AppRole secret ID, used when <see cref="AuthMethod" /> is <see cref="VaultAuthMethod.AppRole" />.
    ///     Optional only for roles created with <c>bind_secret_id=false</c>.
    /// </summary>
    public string? AppRoleSecretId { get; init; }

    /// <summary>
    ///     Mount point of the AppRole auth method. Defaults to <c>approle</c>.
    /// </summary>
    public string? AppRoleMountPoint { get; init; }

    /// <summary>
    ///     Mount point of the KV version 2 secrets engine. Defaults to <c>secret</c>.
    /// </summary>
    public string? KeyValueMountPoint { get; init; }

    /// <summary>
    ///     Field read from a secret when a key has no <c>#field</c> suffix. Defaults to <c>value</c>.
    /// </summary>
    public string? DefaultField { get; init; }

    /// <summary>
    ///     Optional timeout for each Vault HTTP request, in seconds. Leave unset for the VaultSharp default.
    /// </summary>
    public int? TimeoutSeconds { get; init; }

    public string EffectiveKeyValueMountPoint =>
        string.IsNullOrWhiteSpace(KeyValueMountPoint) ? DefaultKeyValueMountPoint : KeyValueMountPoint.Trim('/');

    public string EffectiveAppRoleMountPoint =>
        string.IsNullOrWhiteSpace(AppRoleMountPoint) ? DefaultAppRoleMountPoint : AppRoleMountPoint.Trim('/');

    public string EffectiveDefaultField =>
        string.IsNullOrWhiteSpace(DefaultField) ? DefaultFieldName : DefaultField;

    public bool CanReauthenticate => AuthMethod != VaultAuthMethod.Token;

    internal static bool HasValidAddress(VaultConfigurationModel model)
    {
        return Uri.TryCreate(model.Address, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
    }

    internal static bool HasCredentialsForAuthMethod(VaultConfigurationModel model)
    {
        return model.AuthMethod switch
        {
            VaultAuthMethod.Token => !string.IsNullOrWhiteSpace(model.Token),
            VaultAuthMethod.AppRole => !string.IsNullOrWhiteSpace(model.AppRoleRoleId),
            _ => false
        };
    }

    internal static bool HasValidTimeout(VaultConfigurationModel model)
    {
        return model.TimeoutSeconds is null or > 0;
    }
}
