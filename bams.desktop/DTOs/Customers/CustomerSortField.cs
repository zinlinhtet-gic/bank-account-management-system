namespace bams.desktop.DTOs.Customers;

/// <summary>
/// Customer list columns the server can sort by. Names match the server's CustomerSortField and the
/// SortMemberPath of the sortable Customer List columns.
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
