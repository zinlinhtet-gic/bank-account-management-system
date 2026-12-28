using System.Collections.ObjectModel;
using bams.desktop.Commands;
using bams.desktop.DTOs.Customers;
using bams.desktop.Models;
using bams.desktop.Services;

namespace bams.desktop.ViewModels.Pages.Customers;

/// <summary>
/// The customer table: its rows, loading state, empty state and pagination. Errors are passed back
/// to the page, which shows them.
/// </summary>
public sealed class CustomerTableViewModel : ViewModelBase
{
    private readonly ICustomerService _customerService;

    private CustomerListFilter _lastFilter = new(null, null, null, null, null, null, null);
    private bool _isLoading;
    private int _pageNumber = 1;
    private int _totalPages = 1;
    private int _totalCount;

    // Active column sort (null = server default order). Sent with every page request so the server
    // sorts the whole filtered result before paging, and kept while the user pages or filters.
    private CustomerSortField? _sortBy;
    private bool _sortDescending;

    public CustomerTableViewModel(ICustomerService customerService)
    {
        _customerService = customerService;

        SortCommand = new RelayCommand(ApplySortRequest, CanApplySortRequest);

        NextPageCommand = new AsyncRelayCommand(() => LoadPageAsync(_lastFilter, PageNumber + 1, CancellationToken.None), () => CanGoToNextPage);
        PreviousPageCommand = new AsyncRelayCommand(() => LoadPageAsync(_lastFilter, PageNumber - 1, CancellationToken.None), () => CanGoToPreviousPage);
    }

    /// <summary>Raised when a column-header click changed the sort; the page reloads page 1 with it.</summary>
    public event Action? SortChanged;

    /// <summary>Bound to the grid's header clicks (see DataGridServerSort); parameter is a <see cref="TableSortRequest"/>.</summary>
    public RelayCommand SortCommand { get; }

    public ObservableCollection<CustomerDisplayModel> Customers { get; } = [];

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(IsEmpty));
                RaisePagingCommandsChanged();
            }
        }
    }

    /// <summary>True when a finished load returned no rows (shows the "no customers" message).</summary>
    public bool IsEmpty => !IsLoading && Customers.Count == 0;

    /// <summary>Counter shown next to the table title, e.g. "12 customers".</summary>
    public string CountText => _totalCount == 1 ? "1 customer" : $"{_totalCount} customers";

    public int PageNumber
    {
        get => _pageNumber;
        private set
        {
            if (SetProperty(ref _pageNumber, value))
            {
                OnPropertyChanged(nameof(PageIndicatorText));
                RaisePagingCommandsChanged();
            }
        }
    }

    public int TotalPages
    {
        get => _totalPages;
        private set
        {
            if (SetProperty(ref _totalPages, value))
            {
                OnPropertyChanged(nameof(PageIndicatorText));
                RaisePagingCommandsChanged();
            }
        }
    }

    /// <summary>e.g. "Page 1 of 4".</summary>
    public string PageIndicatorText => $"Page {PageNumber} of {Math.Max(TotalPages, 1)}";

    public bool CanGoToPreviousPage => !IsLoading && PageNumber > 1;

    public bool CanGoToNextPage => !IsLoading && PageNumber < TotalPages;

    public AsyncRelayCommand NextPageCommand { get; }

    public AsyncRelayCommand PreviousPageCommand { get; }

    /// <summary>
    /// Loads page 1 with the given filter. Used on the page's initial load and whenever the filters change.
    /// </summary>
    /// <exception cref="Exceptions.AppException">Server or network failure; the page shows the message.</exception>
    public Task LoadFirstPageAsync(CustomerListFilter filter, CancellationToken cancellationToken)
    {
        return LoadPageAsync(filter, pageNumber: 1, cancellationToken);
    }

    // Loads one page of customers and replaces the rows only after the call succeeds.
    private async Task LoadPageAsync(CustomerListFilter filter, int pageNumber, CancellationToken cancellationToken)
    {
        _lastFilter = filter;

        try
        {
            IsLoading = true;

            var request = new GetCustomersRequest(
                pageNumber,
                filter.CustomerNo,
                filter.CustomerName,
                filter.KycStatus,
                filter.Status,
                filter.RiskLevel,
                filter.StartDate,
                filter.EndDate,
                _sortBy,
                _sortDescending);

            var page = await _customerService.GetCustomersAsync(request, cancellationToken);

            // "No" numbers rows across every page, e.g. row 1 of page 2 is 11 at the default page size.
            var rowOffset = (page.PageNumber - 1) * page.PageSize;

            Customers.Clear();
            for (var index = 0; index < page.Items.Count; index++)
            {
                Customers.Add(CustomerDisplayModel.FromResponse(page.Items[index], rowOffset + index + 1));
            }

            _totalCount = page.TotalCount;
            OnPropertyChanged(nameof(CountText));

            PageNumber = page.PageNumber;
            TotalPages = Math.Max(page.TotalPages, 1);
        }
        finally
        {
            IsLoading = false;
        }
    }

    // A header can be sorted only when it maps to a server sort field (e.g. not the row-number column)
    // and no load is running.
    private bool CanApplySortRequest(object? parameter)
    {
        return !IsLoading && TryMapSortField(parameter, out _);
    }

    // Stores the clicked column/direction, then tells the page to reload page 1 so the sort covers every page.
    private void ApplySortRequest(object? parameter)
    {
        if (!TryMapSortField(parameter, out CustomerSortField field))
        {
            return;
        }

        _sortBy = field;
        _sortDescending = ((TableSortRequest)parameter!).Descending;

        SortChanged?.Invoke();
    }

    // Maps a column's SortMemberPath onto the server's whitelist of sortable fields.
    private static bool TryMapSortField(object? parameter, out CustomerSortField field)
    {
        field = default;

        return parameter is TableSortRequest request
            && Enum.TryParse(request.SortMemberPath, ignoreCase: false, out field)
            && Enum.IsDefined(field);
    }

    private void RaisePagingCommandsChanged()
    {
        NextPageCommand.RaiseCanExecuteChanged();
        PreviousPageCommand.RaiseCanExecuteChanged();
    }
}
