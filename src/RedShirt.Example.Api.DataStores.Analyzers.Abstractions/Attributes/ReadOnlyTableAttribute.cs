namespace RedShirt.Example.Api.DataStores.Analyzers.Abstractions.Attributes;

/// <summary>
///     Generates a read-only data store: <c>GetByIdAsync</c> and <c>SearchAsync</c>, and no POST, PUT, PATCH, or DELETE.
///     <para>
///         For tables the API only reads, such as reference data that another process loads. A read-only table may:
///     </para>
///     <list type="bullet">
///         <item>
///             Leave out <see cref="CreatedAtPropertyAttribute" /> and <see cref="UpdatedAtPropertyAttribute" />.
///             Search then orders by the key, ascending.
///         </item>
///         <item>
///             Mark more than one property <see cref="DbKeyAttribute" />, for a composite primary key. There is then no
///             <c>GetByIdAsync</c>. Search orders by the keys in declaration order, and every key can be filtered. A
///             composite key cannot be combined with <see cref="UpdatedAtPropertyAttribute" />.
///         </item>
///         <item>Use any key type the generator filters on (Guid, an integer, a string, an enum), not only Guid.</item>
///     </list>
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class ReadOnlyTableAttribute : Attribute
{
}
