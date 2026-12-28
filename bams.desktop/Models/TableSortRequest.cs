namespace bams.desktop.Models;

/// <summary>
/// A column-header sort click on a server-paged table: which column (its SortMemberPath) and which
/// direction. The table forwards it to the server so the whole result is sorted before paging.
/// </summary>
public sealed record TableSortRequest(string SortMemberPath, bool Descending);
