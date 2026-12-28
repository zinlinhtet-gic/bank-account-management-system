namespace bams.server.DTO.Customers;

/// <summary>
/// Customer list columns the client may sort by. An explicit whitelist, so the client can never
/// ask the database to order by an arbitrary column.
/// </summary>
public enum CustomerSortField
{
    CustomerNo,
    CustomerType,
    FullName,
    Phone,
    Email,
    CreatedAt
}
