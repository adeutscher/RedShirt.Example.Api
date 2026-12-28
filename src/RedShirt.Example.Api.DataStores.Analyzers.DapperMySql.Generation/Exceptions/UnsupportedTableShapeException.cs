using System;

namespace RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.Exceptions;

/// <summary>
///     A DTO's keys, timestamps or table attributes do not fit the data store it asks for. The generator reports it as
///     a compile error on the DTO instead of failing.
/// </summary>
public class UnsupportedTableShapeException : Exception
{
    public UnsupportedTableShapeException(string message) : base(message)
    {
    }
}
