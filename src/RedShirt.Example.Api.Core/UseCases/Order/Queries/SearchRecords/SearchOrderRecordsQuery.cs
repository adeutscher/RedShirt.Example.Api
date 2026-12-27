namespace RedShirt.Example.Api.Core.UseCases.Order.Queries.SearchRecords;

public record SearchOrderRecordsQuery(
    int PageSize,
    DateTime? CreatedBeforeUtc,
    DateTime? CreatedAfterUtc,
    DateTime? UpdatedBeforeUtc,
    DateTime? UpdatedAfterUtc,
    Guid? CustomerId,
    string? Status,
    string? StatusContains,
    decimal? TotalAmountGreaterThan,
    decimal? TotalAmountLessThan,
    decimal? TotalPriceGreaterThan,
    decimal? TotalPriceLessThan,
    bool TotalPriceIsNull,
    Guid? ContinuationToken);