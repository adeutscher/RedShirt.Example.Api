using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;
using System.Text.RegularExpressions;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.Models;

/// <summary>
///     A secret key split into an Infisical folder and secret name.
/// </summary>
/// <remarks>
///     <list type="bullet">
///         <item>
///             <c>DB_PASSWORD</c> reads <c>DB_PASSWORD</c> from the configured <c>SecretPath</c> folder.
///         </item>
///         <item>
///             <c>database/DB_PASSWORD</c> reads from the <c>database</c> folder below <c>SecretPath</c>.
///         </item>
///         <item>
///             <c>/redis/connection-string</c> (leading slash) reads <c>connection-string</c> from the absolute
///             folder <c>/redis</c>, ignoring <c>SecretPath</c>. This keeps SSM-style keys working.
///         </item>
///     </list>
/// </remarks>
internal sealed partial record InfisicalSecretReference(string Folder, string Name)
{
    /// <summary>
    ///     A folder or secret name. Infisical folder names allow letters, digits, dashes and underscores. Secret
    ///     names are a little looser, so dots are allowed too. Anything else is rejected so keys stay safe to put
    ///     in a URL.
    /// </summary>
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,256}$")]
    private static partial Regex NameRegex();

    private static bool IsValidSegment(string segment)
    {
        return segment is not ("." or "..") && NameRegex().IsMatch(segment);
    }

    private static ApiSecretManagerException Invalid(string key)
    {
        return new ApiSecretManagerException($"Invalid Infisical secret key: {key}")
        {
            CouldBeTransient = false,
            IsHandled = false,
            CouldBeExternallySolvable = false
        };
    }

    internal static bool IsValidFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return true;
        }

        var trimmed = folder.Trim().Trim('/');
        return trimmed.Length == 0 || trimmed.Split('/').All(IsValidSegment);
    }

    /// <summary>
    ///     Normalize a folder to the form Infisical expects: a leading slash and no trailing slash.
    /// </summary>
    internal static string NormalizeFolder(string? folder)
    {
        var trimmed = (folder ?? string.Empty).Trim().Trim('/');
        return "/" + trimmed;
    }

    public static InfisicalSecretReference Parse(string key, string baseFolder)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw Invalid(key);
        }

        var isAbsolute = key.StartsWith('/');
        var segments = key.TrimStart('/').Split('/');

        if (!segments.All(IsValidSegment))
        {
            throw Invalid(key);
        }

        var name = segments[^1];
        var relativeFolder = string.Join('/', segments[..^1]);
        var root = isAbsolute ? "/" : NormalizeFolder(baseFolder);
        var folder = relativeFolder.Length == 0
            ? root
            : NormalizeFolder(root.TrimEnd('/') + "/" + relativeFolder);

        return new InfisicalSecretReference(folder, name);
    }
}
