namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;

/// <summary>
///     How the API authenticates to Vault.
/// </summary>
public enum VaultAuthMethod
{
    /// <summary>
    ///     A pre-issued Vault token, read from <see cref="VaultConfigurationModel.Token" />.
    ///     The token is used as-is and is never renewed by the API.
    /// </summary>
    Token,

    /// <summary>
    ///     AppRole login with <see cref="VaultConfigurationModel.AppRoleRoleId" /> and
    ///     <see cref="VaultConfigurationModel.AppRoleSecretId" />.
    ///     The API logs in again when Vault rejects an expired token.
    /// </summary>
    AppRole
}
