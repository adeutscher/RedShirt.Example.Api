using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using System.Text.RegularExpressions;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;

/// <summary>
///     A secret key split into a KV path and the field to read from it.
/// </summary>
/// <remarks>
///     Keys look like <c>path/to/secret#field</c>. Leading slashes are ignored, so an SSM-style key such as
///     <c>/redis/connection-string</c> reads the default field of <c>redis/connection-string</c>.
/// </remarks>
internal sealed partial record VaultSecretReference(string Path, string Field)
{
    /// <summary>
    ///     A path segment or field name. Deliberately stricter than Vault itself, to keep keys
    ///     safe to put in a URL path and easy to read in configuration.
    /// </summary>
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,256}$")]
    private static partial Regex NameRegex();

    private static ApiSecretManagerException Invalid(string key)
    {
        return new ApiSecretManagerException($"Invalid Vault secret key: {key}")
        {
            CouldBeTransient = false,
            IsHandled = false,
            CouldBeExternallySolvable = false
        };
    }

    public static VaultSecretReference Parse(string key, string defaultField)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw Invalid(key);
        }

        var separator = key.IndexOf('#');
        var rawPath = separator < 0 ? key : key[..separator];
        var field = separator < 0 ? defaultField : key[(separator + 1)..];
        var path = rawPath.TrimStart('/');

        if (path.Length == 0 || !NameRegex().IsMatch(field))
        {
            throw Invalid(key);
        }

        foreach (var segment in path.Split('/'))
        {
            if (segment is "." or ".." || !NameRegex().IsMatch(segment))
            {
                throw Invalid(key);
            }
        }

        return new VaultSecretReference(path, field);
    }
}
