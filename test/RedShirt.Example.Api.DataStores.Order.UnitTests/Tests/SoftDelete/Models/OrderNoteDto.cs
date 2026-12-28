using RedShirt.Example.Api.DataStores.Analyzers.Abstractions.Attributes;
using RedShirt.Example.Api.DataStores.Constants;

namespace RedShirt.Example.Api.DataStores.Order.UnitTests.Tests.SoftDelete.Models;

/// <summary>
///     A test-only sample of a <c>[SoftDelete]</c> table, generated in this test project so the generated delete, lookup
///     by key, and search can be exercised without a table in the schema project. A real soft-deleted table declares its
///     DTO the same way in its data store project, and its table carries the nullable <c>DeletedAtUtc</c> and
///     <c>DeletedBy</c> columns.
/// </summary>
[DbTable("OrderNote", DatabaseConstants.PrimaryDatabaseConnectionStringName)]
[SoftDelete]
public class OrderNoteDto
{
    [DbKey]
    public required Guid Id { get; init; }

    [CreatedAtProperty]
    public required DateTime CreatedAtUtc { get; init; }

    [UpdatedAtProperty]
    public required DateTime UpdatedAtUtc { get; init; }

    public required Guid OrderId { get; init; }
    public required string Text { get; init; }
}
