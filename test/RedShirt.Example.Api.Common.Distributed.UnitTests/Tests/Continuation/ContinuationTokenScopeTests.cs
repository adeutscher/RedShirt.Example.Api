using RedShirt.Example.Api.Common.Distributed.Continuation;

namespace RedShirt.Example.Api.Common.Distributed.UnitTests.Tests.Continuation;

public class ContinuationTokenScopeTests
{
    private static SampleSearch Cached => new()
    {
        PageSize = 10,
        OwnerId = "user-a",
        CustomerId = Guid.Empty,
        IncludeArchived = true
    };

    [Fact]
    public void CacheKey_IsNamespacedByEntity()
    {
        var token = Guid.NewGuid();

        Assert.Equal($"continuation:upload:{token}", ContinuationTokenScope.CacheKey("upload", token));
        Assert.NotEqual(ContinuationTokenScope.CacheKey("upload", token),
            ContinuationTokenScope.CacheKey("product", token));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void CacheKey_Throws_WhenEntityIsBlank(string entity)
    {
        Assert.ThrowsAny<ArgumentException>(() => ContinuationTokenScope.CacheKey(entity, Guid.NewGuid()));
    }

    [Fact]
    public void IsCompatible_IsFalse_WhenIncomingSetsFilterThatCachedDidNot()
    {
        var cached = new SampleSearch {PageSize = 10};

        Assert.False(ContinuationTokenScope.IsCompatible(new SampleSearch {OwnerId = "user-b"}, cached));
    }

    [Fact]
    public void IsCompatible_IsFalse_WhenScopedFilterDiffers()
    {
        Assert.False(ContinuationTokenScope.IsCompatible(new SampleSearch {OwnerId = "user-b"}, Cached));
    }

    [Fact]
    public void IsCompatible_IsTrue_WhenIncomingOmitsEveryFilter()
    {
        Assert.True(ContinuationTokenScope.IsCompatible(new SampleSearch(), Cached));
    }

    [Fact]
    public void IsCompatible_IsTrue_WhenIncomingRepeatsCachedFilters()
    {
        var incoming = new SampleSearch {OwnerId = "user-a", CustomerId = Guid.Empty, IncludeArchived = true};

        Assert.True(ContinuationTokenScope.IsCompatible(incoming, Cached));
    }

    [Fact]
    public void IsCompatible_SkipsIgnoredProperties()
    {
        var incoming = new SampleSearch {PageSize = 50, OwnerId = "user-a"};

        Assert.False(ContinuationTokenScope.IsCompatible(incoming, Cached));
        Assert.True(ContinuationTokenScope.IsCompatible(incoming, Cached, nameof(SampleSearch.PageSize)));
    }

    [Fact]
    public void IsCompatible_TreatsGuidEmptyInNullableAsAFilter()
    {
        // The customer enforcer returns Guid.Empty as a no-access sentinel. It must not be skipped as "unset".
        var cached = new SampleSearch {CustomerId = Guid.NewGuid()};

        Assert.False(ContinuationTokenScope.IsCompatible(new SampleSearch {CustomerId = Guid.Empty}, cached));
    }

    [Fact]
    public void IsCompatible_TreatsNonNullableDefaultAsUnset()
    {
        // IncludeArchived = false is the default, so the cached true is kept.
        Assert.True(ContinuationTokenScope.IsCompatible(new SampleSearch {IncludeArchived = false}, Cached));
    }

    [Fact]
    public void IsCompatible_IsTrue_WhenArrayFilterRepeatsCachedElements()
    {
        // The cached parameters come back from the cache as a new array with the same elements.
        var ids = new[] {Guid.NewGuid(), Guid.NewGuid()};
        var cached = new SampleSearch {IdRange = ids.ToArray()};

        Assert.True(ContinuationTokenScope.IsCompatible(new SampleSearch {IdRange = ids.ToArray()}, cached));
    }

    [Fact]
    public void IsCompatible_IsFalse_WhenArrayFilterDiffers()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var cached = new SampleSearch {IdRange = [first, second]};

        Assert.False(ContinuationTokenScope.IsCompatible(new SampleSearch {IdRange = [first]}, cached));
        Assert.False(ContinuationTokenScope.IsCompatible(new SampleSearch {IdRange = [second, first]}, cached));
        Assert.False(ContinuationTokenScope.IsCompatible(new SampleSearch {IdRange = [first, Guid.NewGuid()]}, cached));
    }

    [Fact]
    public void IsCompatible_IsFalse_WhenArrayFilterIsSetButCachedIsNot()
    {
        Assert.False(ContinuationTokenScope.IsCompatible(new SampleSearch {IdRange = [Guid.NewGuid()]}, Cached));
    }

    [Fact]
    public void IsCompatible_TreatsEmptyArrayAsUnset()
    {
        var cached = new SampleSearch {IdRange = [Guid.NewGuid()]};

        Assert.True(ContinuationTokenScope.IsCompatible(new SampleSearch {IdRange = []}, cached));
    }

    [Fact]
    public void IsCompatible_ComparesStringFiltersAsValues()
    {
        // A string is enumerable, but it is a single value, not a collection filter.
        Assert.True(ContinuationTokenScope.IsCompatible(new SampleSearch {OwnerId = new string("user-a")}, Cached));
        Assert.True(ContinuationTokenScope.IsCompatible(new SampleSearch {OwnerId = string.Empty},
            new SampleSearch {OwnerId = string.Empty}));
    }

    private sealed class SampleSearch
    {
        public Guid[]? IdRange { get; init; }
        public int PageSize { get; init; }
        public string? OwnerId { get; init; }
        public Guid? CustomerId { get; init; }
        public bool IncludeArchived { get; init; }
    }
}