using Dapper;
using Microsoft.Data.Sqlite;
using Moq;
using RedShirt.Example.Api.Common.Distributed.Services.Abstractions;
using RedShirt.Example.Api.Common.Exceptions.Responses;
using RedShirt.Example.Api.DataStores.Analyzers.Abstractions.Attributes;
using RedShirt.Example.Api.DataStores.Common.DapperMySql.Factories;
using RedShirt.Example.Api.DataStores.Common.DapperMySql.Services;
using RedShirt.Example.Api.DataStores.Common.DapperMySql.Services.Resilience;
using RedShirt.Example.Api.DataStores.Common.DapperMySql.Utility;
using RedShirt.Example.Api.DataStores.Constants;
using RedShirt.Example.Api.DataStores.Order.UnitTests.Tests.SoftDelete.Models.Generated;
using System.Data;

namespace RedShirt.Example.Api.DataStores.Order.UnitTests.Tests.SoftDelete;

/// <summary>
///     The generated repository and service of a <c>[SoftDelete]</c> table (the test-only
///     <see cref="Models.OrderNoteDto" />), run against an in-memory SQLite database. SQLite accepts the backtick-quoted
///     SQL the repository builds.
/// </summary>
public class SoftDeleteGenerationTests
{
    private const string Table = "OrderNote";

    private static OrderNoteEntity CreateEntity(Guid? orderId = null, string text = "A note")
    {
        var updated = DateTime.UtcNow.AddMinutes(-10);
        return new OrderNoteEntity
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = updated.AddDays(-1),
            UpdatedAtUtc = updated,
            OrderId = orderId ?? Guid.NewGuid(),
            Text = text
        };
    }

    private static OrderNoteServiceSearchRequest CreateSearchRequest(Guid? orderId = null)
    {
        return new OrderNoteServiceSearchRequest
        {
            PageSize = 10,
            CreatedBeforeUtc = null,
            CreatedAfterUtc = null,
            UpdatedBeforeUtc = null,
            UpdatedAfterUtc = null,
            OrderId = orderId,
            Text = null,
            TextContains = null
        };
    }

    /// <summary>
    ///     A repository over a shared in-memory SQLite database seeded with <paramref name="rows" />. The table has the
    ///     entity's columns and the two soft delete columns, which are not part of the entity.
    /// </summary>
    private static async Task<SqliteStore> CreateStoreAsync(params OrderNoteEntity[] rows)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        SqlMapper.AddTypeHandler(SqliteGuidHandler.Instance);

        // The repository disposes its connection, so it gets its own connection to a shared in-memory database. The
        // keeper connection keeps the database alive for the test.
        var connectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        var keeper = new SqliteConnection(connectionString);
        await keeper.OpenAsync(cancellationToken);

        var properties = typeof(OrderNoteEntity).GetProperties();
        var columns = string.Join(", ",
            properties.Select(p => DatabaseUtility.QuoteResource(DapperDtoSqlHelper.GetColumnName(p))));
        await keeper.ExecuteAsync(
            $"CREATE TABLE `{Table}` ({columns}, " +
            $"{DatabaseUtility.QuoteResource(SoftDeleteAttribute.DeletedAtColumn)} NULL, " +
            $"{DatabaseUtility.QuoteResource(SoftDeleteAttribute.DeletedByColumn)} NULL)");
        if (rows.Length > 0)
        {
            await keeper.ExecuteAsync(
                $"INSERT INTO `{Table}` ({columns}) VALUES ({string.Join(", ", properties.Select(p => "@" + p.Name))})",
                rows);
        }

        var storage = new Mock<IGenericMySqlDtoStorage<OrderNoteEntity, Guid>>();
        storage.Setup(s => s.GetTableName()).Returns(Table);
        var factory = new Mock<ISqlConnectionFactory>();
        factory
            .Setup(f => f.GetMySqlConnectionAsync(
                DatabaseConstants.PrimaryDatabaseConnectionStringName,
                It.IsAny<CancellationToken>()))
            .Returns(async (string _, CancellationToken token) =>
            {
                var repositoryConnection = new SqliteConnection(connectionString);
                await repositoryConnection.OpenAsync(token);
                return repositoryConnection;
            });

        var repository = new MariaDbOrderNoteRepository(
            new Mock<IRemoteCacheService>().Object,
            storage.Object,
            factory.Object,
            new PassThroughRetryWrapperService());
        return new SqliteStore(keeper, repository);
    }

    private static Task<DeletedColumns?> ReadDeletedColumnsAsync(SqliteConnection keeper, Guid id)
    {
        return keeper.QueryFirstOrDefaultAsync<DeletedColumns?>(
            $"SELECT `{SoftDeleteAttribute.DeletedAtColumn}` AS DeletedAtUtc, " +
            $"`{SoftDeleteAttribute.DeletedByColumn}` AS DeletedBy, `UpdatedAtUtc` AS UpdatedAtUtc " +
            $"FROM `{Table}` WHERE `Id` = @id",
            new {id});
    }

    [Fact]
    public async Task DeleteAsync_MarksTheLiveRow_AndKeepsIt()
    {
        var entity = CreateEntity();
        await using var store = await CreateStoreAsync(entity);

        var deleted = await store.Repository.DeleteAsync(entity.Id, "user-1", TestContext.Current.CancellationToken);

        Assert.True(deleted);
        var columns = await ReadDeletedColumnsAsync(store.Keeper, entity.Id);
        Assert.NotNull(columns);
        Assert.NotNull(columns.DeletedAtUtc);
        Assert.Equal("user-1", columns.DeletedBy);
        Assert.True(columns.UpdatedAtUtc > entity.UpdatedAtUtc);
    }

    [Fact]
    public async Task DeleteAsync_ReturnsFalse_ForADeletedRow_AndKeepsTheFirstDelete()
    {
        var entity = CreateEntity();
        await using var store = await CreateStoreAsync(entity);
        await store.Repository.DeleteAsync(entity.Id, "user-1", TestContext.Current.CancellationToken);

        var deletedAgain =
            await store.Repository.DeleteAsync(entity.Id, "user-2", TestContext.Current.CancellationToken);

        Assert.False(deletedAgain);
        Assert.Equal("user-1", (await ReadDeletedColumnsAsync(store.Keeper, entity.Id))?.DeletedBy);
    }

    [Fact]
    public async Task DeleteAsync_ReturnsFalse_ForAnUnknownId()
    {
        await using var store = await CreateStoreAsync(CreateEntity());

        Assert.False(await store.Repository.DeleteAsync(Guid.NewGuid(), "user-1",
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetByIdAsync_FindsALiveRow_AndNotADeletedOne()
    {
        var live = CreateEntity(text: "Live");
        var deleted = CreateEntity(text: "Deleted");
        await using var store = await CreateStoreAsync(live, deleted);
        await store.Repository.DeleteAsync(deleted.Id, "user-1", TestContext.Current.CancellationToken);

        var foundLive = await store.Repository.GetByIdAsync(live.Id, TestContext.Current.CancellationToken);
        var foundDeleted = await store.Repository.GetByIdAsync(deleted.Id, TestContext.Current.CancellationToken);

        Assert.Equal("Live", foundLive?.Text);
        Assert.Null(foundDeleted);
    }

    [Fact]
    public async Task SearchAsync_LeavesDeletedRowsOut()
    {
        var orderId = Guid.NewGuid();
        var live = CreateEntity(orderId, "Live");
        var deleted = CreateEntity(orderId, "Deleted");
        var otherOrder = CreateEntity(text: "Other order");
        await using var store = await CreateStoreAsync(live, deleted, otherOrder);
        await store.Repository.DeleteAsync(deleted.Id, "user-1", TestContext.Current.CancellationToken);

        var all = await store.Repository.SearchAsync(CreateSearchRequest(), null,
            TestContext.Current.CancellationToken);
        var filtered = await store.Repository.SearchAsync(CreateSearchRequest(orderId), null,
            TestContext.Current.CancellationToken);

        Assert.Equal(["Live", "Other order"], all.Records.Select(r => r.Text).Order(StringComparer.Ordinal));
        Assert.Equal("Live", Assert.Single(filtered.Records).Text);
    }

    [Fact]
    public async Task ServiceDeleteAsync_PassesWhoDeleted_AndIsNotFoundTheSecondTime()
    {
        var entity = CreateEntity();
        await using var store = await CreateStoreAsync(entity);
        var service = new OrderNoteService(store.Repository);

        await service.DeleteAsync(entity.Id, "user-1", TestContext.Current.CancellationToken);

        Assert.Equal("user-1", (await ReadDeletedColumnsAsync(store.Keeper, entity.Id))?.DeletedBy);
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            service.DeleteAsync(entity.Id, "user-1", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            service.GetByIdAsync(entity.Id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ServicePatchAsync_IsNotFound_ForADeletedRow()
    {
        var entity = CreateEntity();
        await using var store = await CreateStoreAsync(entity);
        var service = new OrderNoteService(store.Repository);
        await service.DeleteAsync(entity.Id, "user-1", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => service.PatchAsync(
            new OrderNoteServicePatchRequest {Id = entity.Id, OrderId = null, Text = "Changed"},
            TestContext.Current.CancellationToken));
    }

    private sealed class DeletedColumns
    {
        public string? DeletedAtUtc { get; init; }
        public string? DeletedBy { get; init; }
        public DateTime UpdatedAtUtc { get; init; }
    }

    /// <summary>Runs the operation once, with no retries.</summary>
    private sealed class PassThroughRetryWrapperService : IMySqlRetryWrapperService
    {
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> func,
            CancellationToken cancellationToken = default)
        {
            return func(cancellationToken);
        }

        public Task RunAsync(Func<CancellationToken, Task> func, CancellationToken cancellationToken = default)
        {
            return func(cancellationToken);
        }
    }

    /// <summary>
    ///     SQLite stores <see cref="Guid" /> parameters as text, which Dapper does not map back to <see cref="Guid" />.
    ///     Handlers are process-wide. That is fine here: nothing in this test project talks to a real MariaDB.
    /// </summary>
    private sealed class SqliteGuidHandler : SqlMapper.TypeHandler<Guid>
    {
        public static readonly SqliteGuidHandler Instance = new();

        public override Guid Parse(object value)
        {
            return Guid.Parse((string) value);
        }

        public override void SetValue(IDbDataParameter parameter, Guid value)
        {
            parameter.Value = value.ToString();
        }
    }

    private sealed record SqliteStore(SqliteConnection Keeper, MariaDbOrderNoteRepository Repository)
        : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            return Keeper.DisposeAsync();
        }
    }
}
