using System;
using System.Collections.Generic;

namespace RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.Models;

public class PropertyModel
{
    public enum PropertyCategory
    {
        Bool,
        Guid,
        Integer,
        FloatingPointNumber,
        Enum,
        DateTime,
        String
    }

    public string Name { get; set; }
    public string ColumnName { get; set; }
    public string EffectiveName => string.IsNullOrEmpty(ColumnName) ? Name : ColumnName;
    public string Type { get; set; }
    public bool IsNullable { get; set; }
    public bool IsInternallyManaged { get; set; }
    public bool IsRangeSearchable { get; set; }
    public bool CannotFilterBy { get; set; }
    public int FilterPriorityWeight { get; set; }

    public string EntityType => Type;

    public string ServiceType => EntityType;

    public PropertyCategory Category
    {
        get
        {
            if (Type == typeof(Guid).FullName)
            {
                return PropertyCategory.Guid;
            }

            if (Type.Contains(".Enums."))
            {
                // Check for enum based on the namespace that it was placed in.
                // TODO: Improve on this check...
                return PropertyCategory.Enum;
            }

            if (Type == typeof(DateTime).FullName)
            {
                return PropertyCategory.DateTime;
            }

            if (Type == "string" || Type == typeof(string).FullName || Type == typeof(string).FullName)
            {
                return PropertyCategory.String;
            }

            if (Type == "bool")
            {
                return PropertyCategory.Bool;
            }

            // decimal is exact, but it is a fractional number: it gets range filters and no equality filter, like
            // float and double.
            if (new List<string>
                {
                    "float",
                    "double",
                    "decimal"
                }.Contains(Type))
            {
                return PropertyCategory.FloatingPointNumber;
            }

            // ReSharper disable once ConvertIfStatementToReturnStatement
            if (new List<string>
                {
                    "int",
                    "uint",
                    "short",
                    "ushort",
                    "long",
                    "ulong"
                }.Contains(Type))
            {
                return PropertyCategory.Integer;
            }

            throw new Exception($"Unknown property type: {Type}");
        }
    }
}