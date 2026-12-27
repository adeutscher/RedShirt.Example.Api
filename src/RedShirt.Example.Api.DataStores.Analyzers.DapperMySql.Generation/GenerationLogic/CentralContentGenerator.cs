using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using RedShirt.Example.Api.DataStores.Analyzers.Abstractions.Attributes;
using RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.Exceptions;
using RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.Models;
using RedShirt.Example.Api.DataStores.Constants;
using System;
using System.Collections.Generic;
using System.Text;

namespace RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.GenerationLogic;

public static class CentralContentGenerator
{
    private static TableProperties GetTableProperties(INamedTypeSymbol classSymbol)
    {
        var classAttributes = classSymbol.GetAttributes();
        // ReSharper disable once ConvertIfStatementToReturnStatement
        if (classAttributes.FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(DbTableAttribute)) is not
            { } dbTableAttribute)
        {
            throw new DbTableAttributeNotFoundException();
        }

        var tableName = dbTableAttribute.ConstructorArguments[0].Value!.ToString();
        var connectionStringName = dbTableAttribute.ConstructorArguments[1].Value?.ToString() ??
                                   DatabaseConstants.PrimaryDatabaseConnectionStringName;
        var keySearchable = dbTableAttribute.ConstructorArguments[2].Value!.ToString().ToLower() == "true";

        var maxPageSize = (uint) 100; // Default
        if (classAttributes.FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(DbMaxPageSizeAttribute)) is
                { } pageSizeAttribute
            // ReSharper disable once MergeIntoPattern
            && pageSizeAttribute.ConstructorArguments.Length > 0
            && uint.TryParse(pageSizeAttribute.ConstructorArguments[0].Value?.ToString(), out var newPageSize))
        {
            maxPageSize = newPageSize;
        }

        return new TableProperties
        {
            TableName = tableName,
            ConnectionStringName = connectionStringName,
            KeySearchable = keySearchable,
            MaxPageSize = maxPageSize
        };
    }

    private static bool DetermineDoNotGeneratePost(INamedTypeSymbol classSymbol)
    {
        return
            classSymbol.GetAttributes()
                    .FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(DoNotGeneratePostAttribute)) is
                not null;
    }

    private static bool DetermineDoNotGenerateService(INamedTypeSymbol classSymbol)
    {
        return
            classSymbol.GetAttributes()
                    .FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(DoNotGenerateServiceAttribute)) is
                not null;
    }

    private static bool HasClassAttribute(INamedTypeSymbol classSymbol, string attributeName)
    {
        return classSymbol.GetAttributes()
            .FirstOrDefault(attr => attr.AttributeClass!.Name == attributeName) is not null;
    }

    private static ClassSummaryModel GetClassSummary(INamedTypeSymbol classSymbol)
    {
        var ns = classSymbol.ContainingNamespace.ToDisplayString();
        var className = classSymbol.Name;

        var tableProperties = GetTableProperties(classSymbol);

        var props = classSymbol.GetMembers()
            .OfType<IPropertySymbol>()
            .Where(p => p.DeclaredAccessibility == Accessibility.Public && !p.IsStatic)
            .ToList();

        var keyProps = new List<IPropertySymbol>();
        IPropertySymbol? createdProp = null;
        IPropertySymbol? updatedProp = null;
        var properties = new List<PropertyModel>();
        foreach (var prop in props)
        {
            if (prop.GetAttributes()
                    .FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(DbKeyAttribute)) is not null)
            {
                keyProps.Add(prop);
                continue;
            }

            if (prop.GetAttributes()
                    .FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(CreatedAtPropertyAttribute)) is not
                null)
            {
                createdProp = prop;
            }

            if (prop.GetAttributes()
                    .FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(UpdatedAtPropertyAttribute)) is not
                null)
            {
                updatedProp = prop;
            }

            var attributeModel = prop.ToAttributeModel();
            properties.Add(attributeModel);
        }

        var doNotGeneratePost = DetermineDoNotGeneratePost(classSymbol);
        var readOnly = HasClassAttribute(classSymbol, nameof(ReadOnlyTableAttribute));
        var softDelete = HasClassAttribute(classSymbol, nameof(SoftDeleteAttribute));

        ValidateTableShape(className, keyProps, createdProp, updatedProp, readOnly, softDelete);

        if (!readOnly && !doNotGeneratePost &&
            keyProps[0].ToAttributeModel().Category != PropertyModel.PropertyCategory.Guid)
        {
            throw new UnsupportedKeyTypeForPost(
                $"Currently, only {typeof(Guid).FullName} keys are supported for POST calls. If this was in error, then mark the class with [DoNotGeneratePost] attribute.");
        }

        return new ClassSummaryModel
        {
            Namespace = ns,
            TableName = tableProperties.TableName,
            ConnectionStringName = tableProperties.ConnectionStringName,
            MaxSearchPageSize = tableProperties.MaxPageSize,
            // Every key of a composite key can be filtered: a child table is usually read by its parent's key.
            SearchableByKey = tableProperties.KeySearchable || keyProps.Count > 1,
            DtoName = className,
            ReadOnly = readOnly,
            SoftDelete = softDelete,
            DoNotGeneratePost = doNotGeneratePost || readOnly,
            DoNotGenerateService = DetermineDoNotGenerateService(classSymbol),
            Keys = keyProps.Select(k => k.ToAttributeModel()).ToList(),
            CreatedAt = createdProp?.ToAttributeModel(),
            UpdatedAt = updatedProp?.ToAttributeModel(),
            Properties = properties
        };
    }

    /// <summary>
    ///     Rejects DTOs whose keys and timestamps the requested data store cannot handle.
    /// </summary>
    /// <exception cref="UnsupportedTableShapeException">The shape is not supported.</exception>
    private static void ValidateTableShape(string className, List<IPropertySymbol> keyProps,
        IPropertySymbol? createdProp, IPropertySymbol? updatedProp, bool readOnly, bool softDelete)
    {
        if (keyProps.Count == 0)
        {
            throw new UnsupportedTableShapeException($"{className} has no [DbKey] property.");
        }

        if (readOnly)
        {
            if (keyProps.Count > 1 && updatedProp is not null)
            {
                throw new UnsupportedTableShapeException(
                    $"{className} has a composite key and [UpdatedAtProperty]. Search orders a composite key by its keys alone, so leave the timestamp out.");
            }

            if (softDelete && keyProps.Count > 1)
            {
                throw new UnsupportedTableShapeException(
                    $"{className} has a composite key and [SoftDelete]. A soft deleted read-only table needs a single key.");
            }

            return;
        }

        if (keyProps.Count > 1)
        {
            throw new UnsupportedTableShapeException(
                $"{className} has more than one [DbKey]. A composite key is only supported with [ReadOnlyTable].");
        }

        if (createdProp is null || updatedProp is null)
        {
            throw new UnsupportedTableShapeException(
                $"{className} needs [CreatedAtProperty] and [UpdatedAtProperty], unless it is a [ReadOnlyTable].");
        }

        if (softDelete && keyProps[0].ToAttributeModel().Category != PropertyModel.PropertyCategory.Guid)
        {
            throw new UnsupportedTableShapeException(
                $"{className} has [SoftDelete] and a key that is not a {typeof(Guid).FullName}. The generated delete takes a Guid key.");
        }
    }

    private static PropertyModel ToAttributeModel(this IPropertySymbol prop)
    {
        var classAttributes = prop.GetAttributes();
        /* Get Filter Weight */
        var filterWeight = 1; // Default
        if (classAttributes.FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(FilterPriorityWeightAttribute))
                is
                { } filterWeightAttribute
            // ReSharper disable once MergeIntoPattern
            && filterWeightAttribute.ConstructorArguments.Length > 0
            && int.TryParse(filterWeightAttribute.ConstructorArguments[0].Value!.ToString(),
                out var tentativeFilterWeight))
        {
            filterWeight = tentativeFilterWeight;
        }

        /* Return Model */
        return new PropertyModel
        {
            Name = prop.Name,
            ColumnName = string.Empty,
            IsNullable = prop.Type.ToDisplayString().Contains("?"),
            Type = prop.Type.ToDisplayString().Replace("?", string.Empty),
            FilterPriorityWeight = filterWeight,
            CannotFilterBy = prop.GetAttributes()
                .FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(CannotFilterByAttribute)) is not null,
            IsRangeSearchable = prop.GetAttributes()
                .FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(RangeSearchableAttribute)) is not null,
            IsInternallyManaged =
                prop.GetAttributes()
                    .FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(CreatedAtPropertyAttribute)) is not null
                || prop.GetAttributes()
                    .FirstOrDefault(attr => attr.AttributeClass!.Name == nameof(UpdatedAtPropertyAttribute)) is not null
        };
    }

    /// <summary>
    ///     A DTO the generator cannot handle. Reported as a compile error on the DTO, so the cause is clear instead of
    ///     the generator failing and the missing generated types showing up as unrelated errors.
    /// </summary>
#pragma warning disable RS2008 // The generator ships inside this solution, so it does not track analyzer releases.
    private static readonly DiagnosticDescriptor UnsupportedTableShape = new(
        "DSG001",
        "Unsupported table shape",
        "{0}",
        "DataStoreGeneration",
        DiagnosticSeverity.Error,
        true);
#pragma warning restore RS2008

    public static void Generate(SourceProductionContext context, INamedTypeSymbol classSymbol)
    {
        ClassSummaryModel classSummary;
        try
        {
            classSummary = GetClassSummary(classSymbol);
        }
        catch (UnsupportedTableShapeException exception)
        {
            context.ReportDiagnostic(Diagnostic.Create(UnsupportedTableShape,
                classSymbol.Locations.FirstOrDefault(), exception.Message));
            return;
        }

        // Header
        var sb = new StringBuilder();
        sb.AppendLine("// AUTO-GENERATED-CODE, PLEASE DO NOT MODIFY DIRECTLY");
        sb.AppendLine($"// Built: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine("#nullable enable");
        sb.AppendLine($"namespace {classSummary.GeneratedNamespace};");
        sb.WriteEntityInfo(classSummary);
        sb.WriteInternalDtoInfo(classSummary);
        sb
            .WriteServiceInfo(classSummary)
            .WriteRepositoryInfo(classSummary)
            .GetDependencyInjectionStatement(classSummary);
        sb.AppendLine("#nullable disable");

        var filePath = $"{classSummary.BaseName}.g.cs";
        context.AddSource(filePath, SourceText.From(sb.ToString(), Encoding.UTF8));
    }

    private class TableProperties
    {
        public string TableName { get; set; }
        public string ConnectionStringName { get; set; }
        public bool KeySearchable { get; set; }
        public uint MaxPageSize { get; set; }
    }
}