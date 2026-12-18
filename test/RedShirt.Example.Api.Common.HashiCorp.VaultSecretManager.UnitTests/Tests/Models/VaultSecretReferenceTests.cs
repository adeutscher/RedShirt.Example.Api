using RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.Models;
using RedShirt.Example.Api.Common.SecretManagers.Core.Exceptions;

namespace RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager.UnitTests.Tests.Models;

public class VaultSecretReferenceTests
{
    [Theory]
    [InlineData("app/db#password", "app/db", "password")]
    [InlineData("/app/db#password", "app/db", "password")]
    [InlineData("//app/db#password", "app/db", "password")]
    [InlineData("/redis/connection-string", "redis/connection-string", "value")]
    [InlineData("single", "single", "value")]
    [InlineData("a.b/c_d-e#f.g_h-i", "a.b/c_d-e", "f.g_h-i")]
    public void Parse_ValidKey_SplitsPathAndField(string key, string expectedPath, string expectedField)
    {
        var reference = VaultSecretReference.Parse(key, "value");

        Assert.Equal(expectedPath, reference.Path);
        Assert.Equal(expectedField, reference.Field);
    }

    [Fact]
    public void Parse_NoField_UsesDefaultField()
    {
        var reference = VaultSecretReference.Parse("app/db", "password");

        Assert.Equal("password", reference.Field);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/")]
    [InlineData("#field")]
    [InlineData("app/db#")]
    [InlineData("app/db#a#b")]
    [InlineData("app//db")]
    [InlineData("app/db/")]
    [InlineData("app/../db")]
    [InlineData("app/./db")]
    [InlineData("app/d b")]
    [InlineData("app/db?x=1")]
    [InlineData("app/db#fi eld")]
    public void Parse_InvalidKey_ThrowsPermanentNonSolvable(string key)
    {
        var thrown = Assert.Throws<ApiSecretManagerException>(() => VaultSecretReference.Parse(key, "value"));

        Assert.False(thrown.CouldBeTransient);
        Assert.False(thrown.IsHandled);
        Assert.False(thrown.CouldBeExternallySolvable);
    }

    [Fact]
    public void Parse_NullKey_Throws()
    {
        Assert.Throws<ApiSecretManagerException>(() => VaultSecretReference.Parse(null!, "value"));
    }
}
