using RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.Exceptions;
using RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.Extensions;
using RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.Models;
using RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.Utility;
using RedShirt.Example.Api.DataStores.Constants;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.GenerationLogic;

public static class RepositoryLevelGenerator
{
    private static string FormatConnectionStringNameConstant(ClassSummaryModel classSummaryModel)
    {
        // ReSharper disable once ConvertIfStatementToReturnStatement
        if (classSummaryModel.ConnectionStringName == DatabaseConstants.PrimaryDatabaseConnectionStringName)
        {
            return
                $"{classSummaryModel.BaseNamespace}.DataStores.Constants.DatabaseConstants.PrimaryDatabaseConnectionStringName";
        }

        return $"\"{classSummaryModel.ConnectionStringName}\"";
    }

    private static StringBuilder AddSearchMethod(this StringBuilder sb, ClassSummaryModel classSummaryModel)
    {
        return sb.AppendLineWithIndent(
                $"public async {Helper.Taskify(classSummaryModel.ServiceResponseClassSearch)} SearchAsync"
                + $"({classSummaryModel.RequestClassSearch} parameters,"
                + $" {typeof(Guid).FullName}? continuationToken, {typeof(CancellationToken).FullName} cancellationToken = default)")
            .OpenBracket()
            // Load continuation parameters
            .AppendLineWithIndent(2, "ContinuationParameters? continuationParameters = null;")
            .AppendLineWithIndent(2, "if (continuationToken is not null)")
            .OpenBracket(2)
            .AppendLineWithIndent(3,
                $"var continuationParametersKey = {ContinuationScope(classSummaryModel)}.CacheKey(ContinuationEntity, continuationToken.Value);")
            .AppendLineWithIndent(3,
                $"continuationParameters = await {classSummaryModel.BaseNamespace}.Common.Distributed.Extensions.RemoteCacheExtensions.GetObjectAsync<ContinuationParameters>(cacheService, continuationParametersKey, cancellationToken);")
            .CloseBracket(2)
            .AppendLineWithIndent(2,
                $"if (continuationParameters is not null && !{ContinuationScope(classSummaryModel)}.IsCompatible(parameters, continuationParameters.SearchParameters, nameof({classSummaryModel.RequestClassSearch}.PageSize)))")
            .OpenBracket(2)
            .AppendLineWithIndent(3,
                "// Contradicts the caller-scoped request (another caller's token, or changed filters). Start from the first page.")
            .AppendLineWithIndent(3, "continuationParameters = null;")
            .CloseBracket(2)
            .AppendLineWithIndent(2, "if (continuationParameters is not null)")
            .OpenBracket(2)
            .AppendLineWithIndent(3, "// Override parameters with stored parameters for continuation token")
            .AppendLineWithIndent(3, "parameters = continuationParameters.SearchParameters;")
            .CloseBracket(2)
            .AppendLine()
            // Declare queryBuilder
            .AppendLineWithIndent(2, "var queryBuilder = new Dapper.SqlBuilder();")
            .AppendLine()
            // Apply WHERE filters
            .AppendLineWithIndent(2, "/** Apply WHERE filters **/")
            .AppendLineWithIndent(2, "queryBuilder = SetupQueryBuilder(queryBuilder, parameters);")
            .AppendLine()
            // Apply the sort order. It is always generated here and never read from the cache: the keyset condition
            // depends on this exact order, and SQL text read back from Redis would allow SQL injection.
            .AppendLineWithIndent(2, "/** Apply sort order (never read from the cache) **/")
            .AddOrderAndKeyset(classSummaryModel)
            .AppendLine()
            // Set page size
            .AppendLineWithIndent(2, "/* Set Page Size */")
            .AppendLineWithIndent(2, "var pageSize = parameters.PageSize;")
            .AppendLineWithIndent(2, "if (pageSize <= 0){pageSize = MaxPageSize;}")
            // Page size cap
            .AppendLineWithIndent(2, "pageSize = Math.Min(MaxPageSize, pageSize); // Cap at programmed max")
            .AppendLine()
            // Declare SQL command
            .AppendLineWithIndent(2, "/* Declare SQL Command */")
            .AppendLineWithIndent(2, "var @params = new { paramTake = pageSize };")
            .AppendLineWithIndent(2,
                $"var selectList = {classSummaryModel.BaseNamespace}.DataStores.Common.DapperMySql.Utility.DapperDtoSqlHelper.BuildSelectClause(typeof({classSummaryModel.FullEntityName}));")
            .AppendLineWithIndent(2, $"var template = queryBuilder.AddTemplate($\"SELECT {{selectList}} FROM {{"
                                     + $"{classSummaryModel.BaseNamespace}.DataStores.Common.DapperMySql.Utility.DatabaseUtility.QuoteResource({TableNameExpression(classSummaryModel)})"
                                     + "} /**where**/ /**orderby**/ LIMIT @paramTake\", @params);")
            // Declare and act on SQL connection
            .AppendLineWithIndent(2,
                "using var dbConnection = await sqlConnectionFactory.GetMySqlConnectionAsync(ConnectionStringName, cancellationToken);")
            .AppendLineWithIndent(2,
                "// Note: Generated code needs to use extension method directly as we aren't importing any using directives")
            .AppendLineWithIndent(2,
                $"var response = await retryWrapperService.RunAsync(_ => Dapper.SqlMapper.QueryAsync<{classSummaryModel.FullEntityName}>(dbConnection, sql: template.RawSql, param: template.Parameters), cancellationToken);")
            .AppendLineWithIndent(2, "var records = response.Select(ToDto).ToList();")
            .AppendLine()
            // Store continuation parameters
            .AppendLineWithIndent(2, "// Hijack continuation token variable")
            .AppendLineWithIndent(2, "continuationToken = records.Count >= pageSize ? Guid.NewGuid() : null;")
            .AppendLineWithIndent(2, "if (continuationToken.HasValue)")
            .OpenBracket(2)
            .AppendLineWithIndent(3, "// Reason to suspect that there's more to get")
            .AppendLineWithIndent(3, "var lastRecord = records[^1]; // Last element")
            .AppendLineWithIndent(3,
                $"await {classSummaryModel.BaseNamespace}.Common.Distributed.Extensions.RemoteCacheExtensions.SetObjectAsync(cacheService, {ContinuationScope(classSummaryModel)}.CacheKey(ContinuationEntity, continuationToken.Value), new ContinuationParameters")
            .OpenBracket(3)
            .AppendLineWithIndent(4, "SearchParameters = parameters,")
            .AppendLinesWithIndent(4, ContinuationFields(classSummaryModel)
                .Select(field => $"Last{field.Name} = lastRecord.{field.Name},"))
            .AppendLineWithIndent(3, "}, TimeSpan.FromMinutes(5), cancellationToken);")
            .CloseBracket(2)
            // Send response
            .AppendLineWithIndent(2,
                $"return new {classSummaryModel.ServiceResponseClassSearch}")
            .OpenBracket(2)
            .AppendLineWithIndent(3, "Records = records,")
            .AppendLineWithIndent(3, "ContinuationToken = continuationToken")
            .AppendLineWithIndent(2, "};")
            .CloseBracket();
    }

    private static string ContinuationScope(ClassSummaryModel classSummaryModel)
    {
        return $"{classSummaryModel.BaseNamespace}.Common.Distributed.Continuation.ContinuationTokenScope";
    }

    private static StringBuilder AddContinuationParametersClass(this StringBuilder sb,
        ClassSummaryModel classSummaryModel)
    {
        return sb.AppendLineWithIndent("private sealed class ContinuationParameters")
            .OpenBracket()
            .AppendLineWithIndent(2,
                $"public required {classSummaryModel.RequestClassSearch} SearchParameters " +
                "{ get; init; }")
            .AppendLinesWithIndent(2, ContinuationFields(classSummaryModel)
                .Select(field => $"public required {field.Type} Last{field.Name} " + "{ get; init; }"))
            .CloseBracket();
    }

    /// <summary>
    ///     The fields a keyset continuation remembers from the last record: UpdatedAt then the key, or the keys alone
    ///     for a read-only table without timestamps.
    /// </summary>
    private static IEnumerable<PropertyModel> ContinuationFields(ClassSummaryModel classSummaryModel)
    {
        if (classSummaryModel.UpdatedAt is { } updatedAt)
        {
            yield return updatedAt;
        }

        foreach (var key in classSummaryModel.Keys)
        {
            yield return key;
        }
    }

    /// <summary>
    ///     An entity property's column, quoted, as an interpolation hole for generated SQL.
    /// </summary>
    private static string QuotedProperty(ClassSummaryModel classSummaryModel, string propertyName)
    {
        return "{" + classSummaryModel.BaseNamespace +
               ".DataStores.Common.DapperMySql.Utility.DatabaseUtility.QuoteResource(nameof(" +
               classSummaryModel.FullEntityName + "." + propertyName + "))}";
    }

    /// <summary>
    ///     A soft delete column named by <c>SoftDeleteAttribute</c>, quoted, as an interpolation hole.
    /// </summary>
    private static string SoftDeleteColumn(ClassSummaryModel classSummaryModel, string constantName)
    {
        return "{" + classSummaryModel.BaseNamespace +
               ".DataStores.Common.DapperMySql.Utility.DatabaseUtility.QuoteResource(" +
               classSummaryModel.BaseNamespace +
               ".DataStores.Analyzers.Abstractions.Attributes.SoftDeleteAttribute." + constantName + ")}";
    }

    /// <summary>
    ///     The quoted table name, as an interpolation hole. A table without generic storage (a composite key) names
    ///     its table in a constant.
    /// </summary>
    private static string QuotedTable(ClassSummaryModel classSummaryModel)
    {
        return "{" + classSummaryModel.BaseNamespace +
               ".DataStores.Common.DapperMySql.Utility.DatabaseUtility.QuoteResource(" +
               TableNameExpression(classSummaryModel) + ")}";
    }

    private static string TableNameExpression(ClassSummaryModel classSummaryModel)
    {
        return classSummaryModel.UsesGenericStorage ? "genericDtoStorage.GetTableName()" : "TableName";
    }

    /// <summary>
    ///     ORDER BY and the keyset condition for a continuation.
    ///     <list type="bullet">
    ///         <item>With UpdatedAt: newest first, (UpdatedAt, Key) descending.</item>
    ///         <item>Without (read-only tables only): the keys ascending, continuing after the last row's keys.</item>
    ///     </list>
    /// </summary>
    private static StringBuilder AddOrderAndKeyset(this StringBuilder sb, ClassSummaryModel classSummaryModel)
    {
        if (classSummaryModel.UpdatedAt is { } updatedAt)
        {
            var updated = QuotedProperty(classSummaryModel, updatedAt.Name);
            var key = QuotedProperty(classSummaryModel, classSummaryModel.Key.Name);
            return sb
                .AppendLineWithIndent(2, "queryBuilder = queryBuilder.OrderBy($\"" + updated + " DESC\");")
                // The key breaks ties between records updated at the same instant, so pages have a total order.
                .AppendLineWithIndent(2, "queryBuilder = queryBuilder.OrderBy($\"" + key + " DESC\");")
                .AppendLine()
                // Apply ContinuationToken filtering
                .AppendLineWithIndent(2, "if (continuationParameters is not null)")
                .OpenBracket(2)
                .AppendLineWithIndent(3, "queryBuilder = queryBuilder.Where(")
                // Keyset continuation on (UpdatedAt, Key): strictly after the last record in the DESC order.
                // Excluding only the last key repeated records that shared its UpdatedAt value.
                .AppendLineWithIndent(4,
                    "$\"(" + updated + " < @checkpoint OR (" + updated + " = @checkpoint AND " + key + " < @id))\",")
                .AppendLineWithIndent(4, "new")
                .OpenBracket(4)
                .AppendLineWithIndent(5, $"checkpoint = continuationParameters.Last{updatedAt.Name},")
                .AppendLineWithIndent(5, $"id = continuationParameters.Last{classSummaryModel.Key.Name}")
                .AppendLineWithIndent(4, "});")
                .CloseBracket(2);
        }

        foreach (var key in classSummaryModel.Keys)
        {
            sb.AppendLineWithIndent(2,
                "queryBuilder = queryBuilder.OrderBy($\"" + QuotedProperty(classSummaryModel, key.Name) + " ASC\");");
        }

        var columns = string.Join(", ", classSummaryModel.Keys.Select(key => QuotedProperty(classSummaryModel, key.Name)));
        var parameters = string.Join(", ", classSummaryModel.Keys.Select((_, index) => $"@last{index}"));
        var values = string.Join(", ", classSummaryModel.Keys.Select((key, index) =>
            $"last{index} = continuationParameters.Last{key.Name}"));

        return sb
            .AppendLine()
            .AppendLineWithIndent(2, "if (continuationParameters is not null)")
            .OpenBracket(2)
            // Row value comparison: strictly after the last record in key order.
            .AppendLineWithIndent(3, "queryBuilder = queryBuilder.Where(")
            .AppendLineWithIndent(4, "$\"(" + columns + ") > (" + parameters + ")\",")
            .AppendLineWithIndent(4, "new { " + values + " });")
            .CloseBracket(2);
    }

    /// <summary>
    ///     Add generic CRUD through Generic DTO Storage.
    ///     We could eventually cut GenericDtoStorage out of the loop here in the generator. However, it will never be
    ///     completely obsolete because surely some storage classes will still need bespoke implementations of
    ///     core/SQL storage.
    /// </summary>
    /// <param name="sb"></param>
    /// <param name="classSummaryModel"></param>
    /// <returns></returns>
    private static StringBuilder AddGenericCrud(this StringBuilder sb, ClassSummaryModel classSummaryModel)
    {
        if (classSummaryModel.ReadOnly)
        {
            return sb.AddReadOnlyCrud(classSummaryModel);
        }

        if (classSummaryModel.SoftDelete)
        {
            return sb.AddSoftDeleteCrud(classSummaryModel);
        }

        return sb.AppendLine()
            // Delete
            .AppendLineWithIndent(
                $"public {Helper.Taskify("bool")} DeleteAsync({typeof(Guid).FullName} id, {typeof(CancellationToken).FullName} cancellationToken = default)")
            .OpenBracket()
            .AppendLineWithIndent(2,
                "return genericDtoStorage.DeleteByKeyAsync(ConnectionStringName, id, cancellationToken);")
            .CloseBracket()
            .AppendLine()
            // GetById
            .AppendLineWithIndent(
                $"public async {Helper.Taskify(classSummaryModel.FullServiceDtoName + "?")} GetByIdAsync({typeof(Guid).FullName} id, {typeof(CancellationToken).FullName} cancellationToken = default)")
            .OpenBracket()
            .AppendLineWithIndent(2,
                "var entity = await genericDtoStorage.GetByKeyAsync(ConnectionStringName, id, cancellationToken);")
            .AppendLineWithIndent(2, "return entity is null ? null : ToDto(entity);")
            .CloseBracket()
            .AppendLine()
            // Upsert
            .AppendLineWithIndent(
                $"public async {Helper.Taskify(classSummaryModel.FullServiceDtoName)} UpsertAsync({classSummaryModel.FullServiceDtoName} item, {typeof(CancellationToken).FullName} cancellationToken = default)")
            .OpenBracket()
            .AppendLineWithIndent(2,
                "var entity = await genericDtoStorage.UpsertAsync(ConnectionStringName, ToEntity(item), cancellationToken);")
            .AppendLineWithIndent(2, "return ToDto(entity);")
            .CloseBracket();
    }

    /// <summary>
    ///     The only write-free member of a read-only table's repository: the lookup by its single key, by the key's own
    ///     type. A composite key has no lookup, search is its only read.
    /// </summary>
    private static StringBuilder AddReadOnlyCrud(this StringBuilder sb, ClassSummaryModel classSummaryModel)
    {
        if (!classSummaryModel.HasSingleKey)
        {
            return sb;
        }

        if (classSummaryModel.SoftDelete)
        {
            return sb.AddSoftDeleteGetById(classSummaryModel);
        }

        return sb.AppendLine()
            .AppendLineWithIndent(
                $"public async {Helper.Taskify(classSummaryModel.FullServiceDtoName + "?")} GetByIdAsync({classSummaryModel.Key.Type} id, {typeof(CancellationToken).FullName} cancellationToken = default)")
            .OpenBracket()
            .AppendLineWithIndent(2,
                "var entity = await genericDtoStorage.GetByKeyAsync(ConnectionStringName, id, cancellationToken);")
            .AppendLineWithIndent(2, "return entity is null ? null : ToDto(entity);")
            .CloseBracket();
    }

    /// <summary>
    ///     The delete and the lookup by key of a <c>[SoftDelete]</c> table. The delete marks a live row, and the lookup
    ///     leaves deleted rows out. Upsert is the generic one: it updates a row whether or not it is deleted, so a caller
    ///     looks the row up first.
    /// </summary>
    private static StringBuilder AddSoftDeleteCrud(this StringBuilder sb, ClassSummaryModel classSummaryModel)
    {
        var table = QuotedTable(classSummaryModel);
        var key = QuotedProperty(classSummaryModel, classSummaryModel.Key.Name);
        var updatedAt = QuotedProperty(classSummaryModel, classSummaryModel.UpdatedAt!.Name);
        var deletedAt = SoftDeleteColumn(classSummaryModel, "DeletedAtColumn");
        var deletedBy = SoftDeleteColumn(classSummaryModel, "DeletedByColumn");
        var deleteSql = $"UPDATE {table} SET {deletedAt} = @deletedAtUtc, {deletedBy} = @deletedBy, " +
                        $"{updatedAt} = @deletedAtUtc WHERE {key} = @id AND {deletedAt} IS NULL";

        return sb.AppendLine()
            // Delete: mark the live row
            .AppendLineWithIndent(
                $"public async {Helper.Taskify("bool")} DeleteAsync({ServiceLevelGenerator.DeleteParameters(classSummaryModel)})")
            .OpenBracket()
            .AppendLineWithIndent(2, $"var deletedAtUtc = {typeof(DateTime).FullName}.UtcNow;")
            .AppendLineWithIndent(2, "var sql = $\"" + deleteSql + "\";")
            .AppendLineWithIndent(2,
                "using var dbConnection = await sqlConnectionFactory.GetMySqlConnectionAsync(ConnectionStringName, cancellationToken);")
            .AppendLineWithIndent(2,
                "var affected = await retryWrapperService.RunAsync(_ => Dapper.SqlMapper.ExecuteAsync(dbConnection, sql, new { id, deletedBy, deletedAtUtc }), cancellationToken);")
            .AppendLineWithIndent(2, "return affected == 1;")
            .CloseBracket()
            .AddSoftDeleteGetById(classSummaryModel)
            .AppendLine()
            // Upsert
            .AppendLineWithIndent(
                $"public async {Helper.Taskify(classSummaryModel.FullServiceDtoName)} UpsertAsync({classSummaryModel.FullServiceDtoName} item, {typeof(CancellationToken).FullName} cancellationToken = default)")
            .OpenBracket()
            .AppendLineWithIndent(2,
                "var entity = await genericDtoStorage.UpsertAsync(ConnectionStringName, ToEntity(item), cancellationToken);")
            .AppendLineWithIndent(2, "return ToDto(entity);")
            .CloseBracket();
    }

    /// <summary>
    ///     The lookup by key of a <c>[SoftDelete]</c> table, which leaves deleted rows out.
    /// </summary>
    private static StringBuilder AddSoftDeleteGetById(this StringBuilder sb, ClassSummaryModel classSummaryModel)
    {
        var utility = $"{classSummaryModel.BaseNamespace}.DataStores.Common.DapperMySql.Utility";
        var table = QuotedTable(classSummaryModel);
        var key = QuotedProperty(classSummaryModel, classSummaryModel.Key.Name);
        var deletedAt = SoftDeleteColumn(classSummaryModel, "DeletedAtColumn");
        var getSql = $"SELECT {{selectList}} FROM {table} WHERE {key} = @id AND {deletedAt} IS NULL";

        return sb.AppendLine()
            .AppendLineWithIndent(
                $"public async {Helper.Taskify(classSummaryModel.FullServiceDtoName + "?")} GetByIdAsync({classSummaryModel.Key.Type} id, {typeof(CancellationToken).FullName} cancellationToken = default)")
            .OpenBracket()
            .AppendLineWithIndent(2,
                $"var selectList = {utility}.DapperDtoSqlHelper.BuildSelectClause(typeof({classSummaryModel.FullEntityName}));")
            .AppendLineWithIndent(2, "var sql = $\"" + getSql + "\";")
            .AppendLineWithIndent(2,
                "using var dbConnection = await sqlConnectionFactory.GetMySqlConnectionAsync(ConnectionStringName, cancellationToken);")
            .AppendLineWithIndent(2,
                $"var entity = await retryWrapperService.RunAsync(_ => Dapper.SqlMapper.QueryFirstOrDefaultAsync<{classSummaryModel.FullEntityName}>(dbConnection, sql, new {{ id }}), cancellationToken);")
            .AppendLineWithIndent(2, "return entity is null ? null : ToDto(entity);")
            .CloseBracket();
    }

    private static StringBuilder AddWhereQueries(this StringBuilder sb, ClassSummaryModel classSummaryModel)
    {
        var baseNamespace = classSummaryModel.BaseNamespace; // shorthand
        /* Setup Query Builder. Most WHERE statements live here. */
        sb.AppendLine()
            .AppendLineWithIndent(
                $"private static Dapper.SqlBuilder SetupQueryBuilder(Dapper.SqlBuilder builder, {classSummaryModel.RequestClassSearch} parameters)")
            .OpenBracket();

        if (classSummaryModel.SoftDelete)
        {
            // Deleted rows are never found, whatever the filters.
            sb.AppendLineWithIndent(2, "/** Leave out deleted rows **/")
                .AppendLineWithIndent(2,
                    "builder = builder.Where($\"" + SoftDeleteColumn(classSummaryModel, "DeletedAtColumn") +
                    " IS NULL\");");
        }

        var propertiesToSearch = classSummaryModel.Properties.ToList();
        if (classSummaryModel.SearchableByKey)
        {
            propertiesToSearch.AddRange(classSummaryModel.Keys);
        }

        // Start iterating through properties
        foreach (var dtoProperty in propertiesToSearch.OrderByDescending(p => p.FilterPriorityWeight))
        {
            if (dtoProperty.CannotFilterBy)
            {
                // Skip
                continue;
            }

            sb.AppendLineWithIndent(2, $"/** Examining Property: {dtoProperty.Name} **/");

            var baseIndentLevel = 2u;

            if (dtoProperty.IsNullable)
            {
                sb.AppendLineWithIndent(baseIndentLevel,
                        $"if(parameters.{dtoProperty.Name}IsNull)")
                    .OpenBracket(baseIndentLevel)
                    .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                    .AppendLineWithIndent(baseIndentLevel + 2,
                        WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                            dtoProperty.Name, "IS NULL"))
                    .AppendLineWithIndent(baseIndentLevel + 1, ");")
                    .CloseBracket(baseIndentLevel)
                    .AppendLineWithIndent(baseIndentLevel, "else")
                    .OpenBracket(baseIndentLevel)
                    .AppendLineWithIndent(baseIndentLevel,
                        "// Comparison of other fields only matters when we haven't already asserted that the field should be null.");

                baseIndentLevel++;
            }

            var paramName = dtoProperty.Name.ToLower();

            // ReSharper disable once SwitchStatementHandlesSomeKnownEnumValuesWithDefault
            switch (dtoProperty.Category)
            {
                case PropertyModel.PropertyCategory.Bool:

                    if (dtoProperty.IsNullable)
                    {
                        throw new NullableSearchNotSupportedException();
                    }

                    sb.AppendLineWithIndent(baseIndentLevel, $"if(parameters.{dtoProperty.Name}.HasValue)")
                        .OpenBracket(baseIndentLevel)
                        .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                dtoProperty.Name, $"= @{paramName}") + ",")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            "new {" + paramName + $" = parameters.{dtoProperty.Name}.Value" + "}")
                        .AppendLineWithIndent(baseIndentLevel + 1, ");")
                        .CloseBracket(baseIndentLevel);
                    break;
                case PropertyModel.PropertyCategory.Guid:
                case PropertyModel.PropertyCategory.Enum:
                    // both guid and enum handling are flat equals comparisons only

                    if (dtoProperty.IsRangeSearchable)
                    {
                        // Multiple
                        sb.AppendLineWithIndent(baseIndentLevel, $"if(parameters.{dtoProperty.Name}Range.Length > 0)")
                            .OpenBracket(baseIndentLevel)
                            .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                            .AppendLineWithIndent(baseIndentLevel + 2,
                                WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                    dtoProperty.Name, $"IN @{paramName}") + ",")
                            .AppendLineWithIndent(baseIndentLevel + 2,
                                "new {" + paramName + $" = parameters.{dtoProperty.Name}Range" + "}")
                            .AppendLineWithIndent(baseIndentLevel + 1, ");")
                            .CloseBracket(baseIndentLevel);
                    }
                    else
                    {
                        // Singular
                        sb.AppendLineWithIndent(baseIndentLevel, $"if(parameters.{dtoProperty.Name}.HasValue)")
                            .OpenBracket(baseIndentLevel)
                            .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                            .AppendLineWithIndent(baseIndentLevel + 2,
                                WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                    dtoProperty.Name, $"= @{paramName}") + ",")
                            .AppendLineWithIndent(baseIndentLevel + 2,
                                "new {" + paramName + $" = parameters.{dtoProperty.Name}.Value" + "}")
                            .AppendLineWithIndent(baseIndentLevel + 1, ");")
                            .CloseBracket(baseIndentLevel);
                    }

                    break;
                case PropertyModel.PropertyCategory.Integer:
                case PropertyModel.PropertyCategory.FloatingPointNumber:
                    /* Equals (only for integers) */

                    if (dtoProperty.Category == PropertyModel.PropertyCategory.Integer)
                    {
                        sb.AppendLineWithIndent(baseIndentLevel, $"if(parameters.{dtoProperty.Name}.HasValue)")
                            .OpenBracket(baseIndentLevel)
                            .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                            .AppendLineWithIndent(baseIndentLevel + 2,
                                WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                    dtoProperty.Name, $"= @{paramName}") + ",")
                            .AppendLineWithIndent(baseIndentLevel + 2,
                                "new {" + paramName + $" = parameters.{dtoProperty.Name}.Value" + "}")
                            .AppendLineWithIndent(baseIndentLevel + 1, ");")
                            .CloseBracket(baseIndentLevel);
                    }

                    /* Greater Than / Less Than */

                    // Greater Than
                    sb.AppendLineWithIndent(baseIndentLevel, $"if(parameters.{dtoProperty.Name}GreaterThan.HasValue)")
                        .OpenBracket(baseIndentLevel)
                        .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                dtoProperty.Name, $"> @{paramName}GreaterThan") + ",")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            "new {" + paramName + $"GreaterThan = parameters.{dtoProperty.Name}GreaterThan.Value" + "}")
                        .AppendLineWithIndent(baseIndentLevel + 1, ");")
                        .CloseBracket(baseIndentLevel);

                    // Less Than
                    sb.AppendLineWithIndent(baseIndentLevel, $"if(parameters.{dtoProperty.Name}LessThan.HasValue)")
                        .OpenBracket(baseIndentLevel)
                        .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                dtoProperty.Name, $"< @{paramName}LessThan") + ",")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            "new {" + paramName + $"LessThan = parameters.{dtoProperty.Name}LessThan.Value" + "}")
                        .AppendLineWithIndent(baseIndentLevel + 1, ");")
                        .CloseBracket(baseIndentLevel);

                    break;

                case PropertyModel.PropertyCategory.DateTime:

                    /*
                     * Attempt to get a simplified name.
                     * At the moment it's made for properties like 'CreatedAtUtc' and 'UpdatedAtUtc'
                     */
                    var malleableName = Regex.Replace(dtoProperty.Name, "Utc$", string.Empty);
                    var hadUtc = malleableName != dtoProperty.Name;
                    malleableName = Regex.Replace(malleableName, "At$", string.Empty);
                    var restoreUtc = hadUtc ? "Utc" : string.Empty;

                    // Before
                    sb.AppendLineWithIndent(baseIndentLevel,
                            $"if(parameters.{malleableName}Before{restoreUtc}.HasValue)")
                        .OpenBracket(baseIndentLevel)
                        .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                dtoProperty.Name, $"< @{malleableName.ToLower()}Before") + ",")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            "new {" + malleableName.ToLower() +
                            $"Before = parameters.{malleableName}Before{restoreUtc}.Value" +
                            "}")
                        .AppendLineWithIndent(baseIndentLevel + 1, ");")
                        .CloseBracket(baseIndentLevel);

                    // After
                    sb.AppendLineWithIndent(baseIndentLevel,
                            $"if(parameters.{malleableName}After{restoreUtc}.HasValue)")
                        .OpenBracket(baseIndentLevel)
                        .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                dtoProperty.Name, $"> @{malleableName.ToLower()}After") + ",")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            "new {" + malleableName.ToLower() +
                            $"After = parameters.{malleableName}After{restoreUtc}.Value" +
                            "}")
                        .AppendLineWithIndent(baseIndentLevel + 1, ");")
                        .CloseBracket(baseIndentLevel);

                    break;
                // Regular string
                case PropertyModel.PropertyCategory.String:

                    /* Equals */
                    sb.AppendLineWithIndent(baseIndentLevel,
                            $"if(!string.IsNullOrWhiteSpace(parameters.{dtoProperty.Name}))")
                        .OpenBracket(baseIndentLevel)
                        .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                dtoProperty.Name, $"= @{paramName}") + ",")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            "new {" + paramName + $" = parameters.{dtoProperty.Name}" + "}")
                        .AppendLineWithIndent(baseIndentLevel + 1, ");")
                        .CloseBracket(baseIndentLevel);

                    /* Contains */
                    sb.AppendLineWithIndent(baseIndentLevel,
                            $"if(!string.IsNullOrWhiteSpace(parameters.{dtoProperty.Name}Contains))")
                        .OpenBracket(baseIndentLevel)
                        .AppendLineWithIndent(baseIndentLevel + 1, "builder = builder.Where(")
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            WrapSimpleDatabaseUtilityQuoteString(baseNamespace, classSummaryModel.FullEntityName,
                                dtoProperty.Name,
                                $"LIKE @{paramName}Contains {{{baseNamespace}.DataStores.Common.DapperMySql.Utility.SqlQueryHelper.LikeEscapeClause}}") +
                            ",")
                        // Escape the caller's wildcards so Contains means a literal substring match.
                        .AppendLineWithIndent(baseIndentLevel + 2,
                            "new {" + paramName +
                            $"Contains = {baseNamespace}.DataStores.Common.DapperMySql.Utility.SqlQueryHelper.EncodeTermForLike(parameters.{dtoProperty.Name}Contains)" +
                            "}")
                        .AppendLineWithIndent(baseIndentLevel + 1, ");")
                        .CloseBracket(baseIndentLevel);

                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            } // end switch

            if (dtoProperty.IsNullable)
            {
                sb
                    .CloseBracket(baseIndentLevel - 1);
            }
        } // end foreach

        return sb.AppendLineWithIndent(2, "return builder;")
            .CloseBracket(); /* End Setup Query Builder */
    }

    private static string WrapSimpleDatabaseUtilityQuoteString(string baseNamespace, string dtoPath,
        string propertyName, string comparison)
    {
        var subSb = new StringBuilder();
        subSb.Append(
            "$\"{" + baseNamespace + ".DataStores.Common.DapperMySql.Utility.DatabaseUtility.QuoteResource(nameof(" +
            dtoPath);
        subSb.Append($".{propertyName}))" + "} " + comparison);

        return subSb
            .Append("\"")
            .ToString();
    }

    private static string WrapCheckNullDatabaseUtilityQuoteString(string baseNamespace, string dtoPath,
        string propertyName, string comparison)
    {
        var subSb = new StringBuilder();
        subSb.Append(
            "$\"{" + baseNamespace + ".DataStores.Common.DapperMySql.Utility.DatabaseUtility.QuoteResource(nameof(" +
            dtoPath);
        subSb.Append($".{propertyName}))" + "} IS NOT NULL");
        subSb.Append(" AND {" + baseNamespace +
                     ".DataStores.Common.DapperMySql.Utility.DatabaseUtility.QuoteResource(nameof(" +
                     dtoPath);
        subSb.Append($".{propertyName}))" + "} " + comparison);

        return subSb
            .Append("\"")
            .ToString();
    }

    public static StringBuilder WriteRepositoryInfo(this StringBuilder sb, ClassSummaryModel classSummaryModel)
    {
        var baseNamespace = classSummaryModel.BaseNamespace; // shorthand
        sb
            .AppendLine()
            .AppendLine($"internal class {classSummaryModel.RepositoryName}(")
            .AppendLineWithIndent(2,
                $"{baseNamespace}.Common.Distributed.Services.Abstractions.IRemoteCacheService cacheService,")
            .AppendLineWithIndent(2, classSummaryModel.UsesGenericStorage
                ? $"{baseNamespace}.DataStores.Common.DapperMySql.Services.IGenericMySqlDtoStorage<{classSummaryModel.FullEntityName}, {classSummaryModel.Key.Type}> genericDtoStorage,"
                : "// A composite key: no GenericMySqlDtoStorage, whose lookups take a single key.")
            .AppendLineWithIndent(2,
                $"{baseNamespace}.DataStores.Common.DapperMySql.Factories.ISqlConnectionFactory sqlConnectionFactory,")
            .AppendLineWithIndent(2,
                $"{baseNamespace}.DataStores.Common.DapperMySql.Services.Resilience.IMySqlRetryWrapperService retryWrapperService")
            .AppendLineWithIndent(
                $") : {classSummaryModel.RepositoryInterfaceName}")
            .OpenBracket(0)
            .AppendLineWithIndent($"private const int MaxPageSize = {classSummaryModel.MaxSearchPageSize};")
            .AppendLineWithIndent(
                $"private const string ContinuationEntity = \"{classSummaryModel.BaseName.ToLowerInvariant()}\";")
            .AppendLineWithIndent(
                $"private const string ConnectionStringName = {FormatConnectionStringNameConstant(classSummaryModel)};");

        if (!classSummaryModel.UsesGenericStorage)
        {
            sb.AppendLineWithIndent($"private const string TableName = \"{classSummaryModel.TableName}\";");
        }

        sb
            .WriteDtoEntityMapping(classSummaryModel)
            .AddWhereQueries(classSummaryModel)
            .AddGenericCrud(classSummaryModel)
            .AddSearchMethod(classSummaryModel)
            .AddContinuationParametersClass(classSummaryModel);

        sb
            .CloseBracket(0); // End class

        return sb;
    }
}