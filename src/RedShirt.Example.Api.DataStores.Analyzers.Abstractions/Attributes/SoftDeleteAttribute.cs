namespace RedShirt.Example.Api.DataStores.Analyzers.Abstractions.Attributes;

/// <summary>
///     Marks a table whose rows are soft deleted. The table has a nullable <c>DeletedAtUtc</c> datetime and a nullable
///     <c>DeletedBy</c> string, which are not properties of the DTO. The generated repository leaves deleted rows out
///     of the search and of the lookup by key, and its delete sets those two columns instead of removing the row. The
///     delete then takes who deleted it.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class SoftDeleteAttribute : Attribute
{
    public const string DeletedAtColumn = "DeletedAtUtc";
    public const string DeletedByColumn = "DeletedBy";
}
