using RedShirt.Example.Api.Common.Infisical.SecretManager.Models;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;

namespace RedShirt.Example.Api.Common.Infisical.SecretManager.UnitTests.Tests.Models;

public class InfisicalSecretReferenceTests
{
    [Theory]
    [InlineData("DB_PASSWORD", "/", "/", "DB_PASSWORD")]
    [InlineData("DB_PASSWORD", "/api", "/api", "DB_PASSWORD")]
    [InlineData("DB_PASSWORD", "api/", "/api", "DB_PASSWORD")]
    [InlineData("database/DB_PASSWORD", "/api", "/api/database", "DB_PASSWORD")]
    [InlineData("database/DB_PASSWORD", "/", "/database", "DB_PASSWORD")]
    [InlineData("/redis/connection-string", "/api", "/redis", "connection-string")]
    [InlineData("/TOP_LEVEL", "/api", "/", "TOP_LEVEL")]
    [InlineData("//a/b.c", "/", "/a", "b.c")]
    public void Parse_ValidKey_ResolvesFolderAndName(string key, string baseFolder, string folder, string name)
    {
        var reference = InfisicalSecretReference.Parse(key, baseFolder);

        Assert.Equal(folder, reference.Folder);
        Assert.Equal(name, reference.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("/")]
    [InlineData("a/")]
    [InlineData("a//b")]
    [InlineData("../b")]
    [InlineData("a/./b")]
    [InlineData("a b")]
    [InlineData("a?b")]
    [InlineData("a#b")]
    [InlineData("a%2Fb")]
    public void Parse_InvalidKey_ThrowsPermanentNonSolvable(string key)
    {
        var thrown = Assert.Throws<ApiSecretManagerException>(() => InfisicalSecretReference.Parse(key, "/"));

        Assert.False(thrown.CouldBeTransient);
        Assert.False(thrown.IsHandled);
        Assert.False(thrown.CouldBeExternallySolvable);
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("/", "/")]
    [InlineData(" /api/v1/ ", "/api/v1")]
    [InlineData("api", "/api")]
    public void NormalizeFolder(string? folder, string expected)
    {
        Assert.Equal(expected, InfisicalSecretReference.NormalizeFolder(folder));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("/", true)]
    [InlineData("/api/v1", true)]
    [InlineData("/api//v1", false)]
    [InlineData("/api/../v1", false)]
    [InlineData("/a b", false)]
    public void IsValidFolder(string? folder, bool expected)
    {
        Assert.Equal(expected, InfisicalSecretReference.IsValidFolder(folder));
    }
}
