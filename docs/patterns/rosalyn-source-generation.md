# Rosalyn Source Generation

This document describes the standards and decisions made around the use of Rosalyn Source Generators.

## History

The use of source generation came about when I faced the following project constraints and hurdles:

* I was facing a large-scale personal project.
* As the only developer, my resources were limited.
* The project was very data-driven and needed CRUD endpoints for a large number of tables.
* The tables themselves were very standard (ID, modification dates, string/int values), leading to lots of repetition.
* APIs could in theory support the main application and support applications that populate or manipulate data while
  maintaining a principle of single ownership over a table.
* I didn't want to revisit tables for fundamental technical debt.
* I wanted my database tables classes to be as consistent as possible.
* The project was very experimental, so database tables were experimental as well.

With these constraints, I needed a solution that massively cut down on implementation turnaround time. I needed to get
my turnaround time cut down to the point where I wouldn't feel like I wasted my time and resources even if I decided the
next day to not use a particular table at all. I had already developed a series of generic handlers for handling simple
CRUD operations, but adding search functionality was still a lengthy task with lots of fiddly bits to get wrong by
accident.

I settled on a system of using Source Generation to generate the Service and Repository layers of accessing a table.
Rosalyn Source Generators were a good fit because of their deterministic nature. Simple tables could be maintained
according to a consistent standard without having to invest much time or any resources such as LLM tokens.
Endpoint/CQRS-level implementation of endpoints remained a separate task because of their greater chance of having
bespoke requirements per table such as authorization or validation.

## Table Shapes

A DTO marked `[DbTable]` gets a repository, a service, and their request and response classes. By default the table
has one Guid `[DbKey]`, a `[CreatedAtProperty]` and an `[UpdatedAtProperty]`, and the generator writes GET, search,
POST, PUT, PATCH and DELETE. Search orders newest first, by `UpdatedAt` and then the key, both descending.

Two class attributes change that shape.

### Soft Delete

`[SoftDelete]` marks a table whose rows are kept when they are deleted. The table has two columns that are not
properties of the DTO:

| Column         | Type              | Holds                                    |
| -------------- | ----------------- | ---------------------------------------- |
| `DeletedAtUtc` | nullable datetime | When the row was deleted, or null if not |
| `DeletedBy`    | nullable string   | Who deleted it                           |

The column names are the `SoftDeleteAttribute.DeletedAtColumn` and `SoftDeleteAttribute.DeletedByColumn` constants.

* Search and the lookup by key leave out rows with `DeletedAtUtc` set.
* Delete takes who deleted the row (`DeleteAsync(id, deletedBy, cancellationToken)`) and sets both columns and
  `UpdatedAt` on a live row. Deleting a row that is already deleted, or missing, is a not found.
* Upsert is the generic one and does not look at `DeletedAtUtc`. The generated PUT and PATCH look the row up first, so
  they treat a deleted row as missing. A PUT then writes over the deleted row's other columns but leaves it deleted.
* The key must be a Guid.

### Read-Only Tables

`[ReadOnlyTable]` generates only `GetByIdAsync` and `SearchAsync`, with no POST, PUT, PATCH or DELETE, for tables the
API reads but does not own, such as reference data that another process loads. A read-only table may:

* Leave out `[CreatedAtProperty]` and `[UpdatedAtProperty]`. Search then orders by the key, ascending, and a
  continuation token carries on after the last key.
* Mark more than one property `[DbKey]`, for a composite primary key. There is then no `GetByIdAsync`. Search orders by
  the keys in declaration order, ascending, every key can be filtered, and the repository does not use
  `GenericMySqlDtoStorage` (its lookups take a single key). A composite key cannot have `[UpdatedAtProperty]`.
* Use any key type the generator filters on: a Guid, an integer, a string or an enum. `GetByIdAsync` takes the key's own
  type.

`[ReadOnlyTable]` can be combined with `[SoftDelete]` on a table with a single key. Reads then leave deleted rows out.

### Unsupported Shapes

A DTO the generator cannot handle is reported as compile error `DSG001` on the DTO, with the reason, instead of failing
the generator. For example:

* No `[DbKey]` property.
* More than one `[DbKey]` without `[ReadOnlyTable]`.
* A missing `[CreatedAtProperty]` or `[UpdatedAtProperty]` without `[ReadOnlyTable]`.
* A composite key with `[UpdatedAtProperty]`.
* `[SoftDelete]` with a key that is not a Guid (outside a read-only table), or with a composite key.

The generator's tests (`RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.UnitTests`) compile each of these
shapes. Add a case there when adding an option.

### LIKE Patterns

The generated `Contains` filters use `SqlQueryHelper.EncodeTermForLike`, which escapes the caller's `%` and `_` and wraps
the term in `%`. Hand-written queries that need a prefix or suffix match use `SqlQueryHelper.EscapeForLike`, which
escapes without adding wildcards, and append `SqlQueryHelper.LikeEscapeClause`:

```csharp
// `Name` LIKE @prefix ESCAPE '!'
var prefix = SqlQueryHelper.EscapeForLike(term) + "%";
```

## Debugging

If you are developing new features for source generation, you may find that the standard build for solution or the
ASP.NET subproject does not express errors in the generation very well. Generally, it shall only print the exception
message with no further context.

The way around this is to print out the compiler's SARIF logs:

```bash
dotnet build src/RedShirt.Example.Api.Implementations.Orders/RedShirt.Example.Api.Implementations.Orders.csproj \
  /p:ErrorLog=compiler-diagnostics.sarif.log
find . -name '*sarif.log'
```

The stack trace should be in the logs for the project that you targeted:

```bash
less ./src/RedShirt.Example.Api.Implementations.Orders/compiler-diagnostics.sarif.log
```

If the build does not show up, run `dotnet clean` to ensure a fresh build:

```bash
dotnet clean
```

## Debugging Source Generation Not Appearing (Rider)

Generated files typically show up in a C# project under **Dependencies / .NET <VERSION> / Source Generators**. If this
**Source Generators** folder is not showing up and the source generator phase of the build appears to be working, then
you may need to click the UI button for **Restart Roslyn Analyzers and Source Generators**. In JetBrains Rider, it can
be found at It can be found as an item in the Rosalyn Analyzers menu in the bottom-right of the main window. I can only
describe the Rosalyn logo as "a weird branch-y thing".