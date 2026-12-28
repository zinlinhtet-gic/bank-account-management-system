using bams.server.Models.Customers;

namespace bams.server.DTO.Customers;

/// <summary>
/// Query parameters for listing customers: 1-based page number (page size is fixed by
/// <see cref="Constants.CustomerConstants.CustomersPageSize"/>) plus optional filters.
/// Each supplied filter narrows the result; omitted filters are not applied.
/// <see cref="StartDate"/>/<see cref="EndDate"/> filter by the customer's created date
/// (inclusive on both ends). <see cref="SortBy"/>/<see cref="SortDescending"/> order the whole
/// filtered result before it is paged; omitting <see cref="SortBy"/> keeps the default order (by Id).
/// </summary>
public sealed record GetCustomersRequest(
    int PageNumber,
    string? CustomerNo,
    string? CustomerName,
    KycStatus? KycStatus,
    string? Status,
    RiskLevel? RiskLevel,
    DateOnly? StartDate,
    DateOnly? EndDate,
    CustomerSortField? SortBy = null,
    bool SortDescending = false);
