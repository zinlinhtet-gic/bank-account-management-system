using bams.desktop.Constants;
using System.Windows.Input;
using bams.desktop.Commands;
using bams.desktop.Services;
using bams.desktop.Exceptions;
using bams.desktop.Utils;
using bams.desktop.ViewModels.Pages;
using bams.desktop.ViewModels.Pages.Accounting;
using Bams.Desktop.Components.NavBar;
using bams.desktop.ViewModels.Pages.Audit;
namespace bams.desktop.ViewModels;

/// <summary>
/// Main ViewModel that coordinates the application shell with navigation.
/// Manages the NavBar, content area, and overall application state.
/// </summary>
public sealed class MainViewModel : ViewModelBase
{
    private readonly AuthContext _authContext;
    private readonly INavigationService _navigationService;
    private readonly ScheduledJobFailuresViewModel _scheduledJobFailures;
    private readonly NotificationsViewModel _notifications;
    private readonly ICashOperationsClientService _cashOperationsService;
    private readonly OfficerCashSessionContext _cashSessionContext;
    private readonly IDialogService _dialogService;
    private readonly IPersonalPreferenceService _personalPreferenceService;
    // Set once the server confirms the user's role may edit at least one personal setting.
    private bool _hasPersonalPreferences;
    private object? _currentPage;
    private object? _previousPage;
    private string _activeItem = string.Empty;
    private string _currentPageLabel = string.Empty;
    public string CurrentPageLabel
    {
        get => _currentPageLabel;
        private set
        {
            _currentPageLabel = value;
            AppLog.WriteActivity($"Open screen \"{AppLog.ActivityField(value)}\"");
        }
    }
    private string _previousPageLabel = string.Empty;
    private CancellationTokenSource? _pageInitializationCancellation;
    // Record a clicked notification wants selected on the page being opened.
    private (string TargetType, long TargetId)? _pendingNotificationFocus;

    public MainViewModel(AuthContext authContext, INavigationService navigationService, NavBarViewModel navBarViewModel,
        ScheduledJobFailuresViewModel scheduledJobFailures,
        NotificationsViewModel notifications,
        ICashOperationsClientService cashOperationsService,
        OfficerCashSessionContext cashSessionContext,
        IDialogService dialogService,
        IPersonalPreferenceService personalPreferenceService)
    {
        _personalPreferenceService = personalPreferenceService;
        _authContext = authContext;
        _navigationService = navigationService;
        NavBar = navBarViewModel;
        _scheduledJobFailures = scheduledJobFailures;
        _cashOperationsService = cashOperationsService;
        _cashSessionContext = cashSessionContext;
        _dialogService = dialogService;
        _cashSessionContext.PropertyChanged += OnCashSessionContextPropertyChanged;
        _scheduledJobFailures.EndOfDayRequested += OpenEndOfDay;
        if (_authContext.HasPermission(PermissionCodes.ScheduledJobManagement))
            _scheduledJobFailures.Start();
        // Every role has a task inbox, so the bell polls for all signed-in users.
        _notifications = notifications;
        _notifications.OpenRequested += OpenNotificationTarget;
        _notifications.Start();
        
        // Wire up navigation from NavBar
        NavBar.NavigateCommand = new RelayCommand(NavigateToPage);
        LogoutCommand = new RelayCommand(_ => OnLogoutRequested?.Invoke());
        
        // Initialize with user info from AuthContext
        UpdateUserInfo();
        LoadPersonalPreferencesAvailabilityAsync();

        // Load initial page
        if (IsOfficer)
            _cashSessionContext.Reset();
        NavigateToPage(IsOfficer ? PageNames.CashReconciliation : GetDefaultPageForRole());
        if (IsOfficer)
            CheckOfficerCashSessionAsync();
    }

    public NavBarViewModel NavBar { get; }
    public ScheduledJobFailuresViewModel ScheduledJobFailures => _scheduledJobFailures;
    public NotificationsViewModel Notifications => _notifications;
    public bool CanManageScheduledJobs => _authContext.HasPermission(PermissionCodes.ScheduledJobManagement);
    public bool IsOfficerWriteDisabled => IsOfficer && !_cashSessionContext.HasOpenSession;

    public RelayCommand LogoutCommand { get; }

    public event Action? OnLogoutRequested;

    public object? CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (SetProperty(ref _currentPage, value))
            {
                OnPropertyChanged(nameof(HasCurrentPage));
            }
        }
    }

    public bool HasCurrentPage => CurrentPage != null;

    public string ActiveItem
    {
        get => _activeItem;
        private set
        {
            if (SetProperty(ref _activeItem, value))
            {
                NavBar.ActiveItem = value;
            }
        }
    }

    /// <summary>
    /// Navigates to a page based on the navigation item label.
    /// </summary>
    private async void NavigateToPage(object? parameter)
    {
        // Taken up front so a cancelled navigation never applies the focus to a later page.
        var notificationFocus = _pendingNotificationFocus;
        _pendingNotificationFocus = null;

        if (parameter == null)
            return;

        var pageLabel = parameter.ToString();
        if (string.IsNullOrEmpty(pageLabel))
            return;

        // My Preferences exists only when the server listed an editable setting for this user's role.
        if (pageLabel == PageNames.PersonalPreferences && !_hasPersonalPreferences)
        {
            AppLog.WriteInformation("Navigation to My Preferences was rejected because no setting is editable for this role.");
            return;
        }

        // End of Day is a manager-only workspace. Keep programmatic navigation (for example,
        // a stale command or a future notification route) consistent with the sidebar.
        if (pageLabel == PageNames.EndOfDay && !_authContext.HasPermission(PermissionCodes.EndOfDayApproval))
        {
            AppLog.WriteInformation("Navigation to End of Day was rejected because the user lacks end_of_day_approval.");
            return;
        }

        if (IsOfficer && CurrentPage is SessionManagementViewModel &&
            pageLabel != PageNames.CashReconciliation && pageLabel != PageNames.AssignedReconciliationTasks && !_cashSessionContext.HasOpenSession)
        {
            var continueNavigation = _dialogService.Confirm(new ConfirmDialogOptions(
                "Cash session required",
                "If no opened session, no write can be done.",
                "Continue",
                "Stay on session page"));
            if (!continueNavigation)
                return;
        }

        if (CurrentPage is ReconciliationProposalEditorViewModel editor && !await editor.ConfirmLeaveAsync()) return;
        var viewModel = _navigationService.GetPageViewModel(pageLabel);
        if (viewModel != null)
        {
            if (viewModel is SessionPageViewModel sessionPage) sessionPage.NavigateRequested += OpenSessionPage;
            if (viewModel is ReconciliationOperationViewModel operation)
                operation.NavigateRequested += OpenReconciliationOperation;
            if (viewModel is EndOfDayViewModel endOfDay)
                endOfDay.NavigateRequested += OpenReconciliationOperation;
            if (viewModel is GeneralLedgerViewModel generalLedger)
            {
                generalLedger.DetailRequested += OpenGlAccountDetail;
            }

            if (viewModel is TransactionAuditViewModel transactionAudit)
            {
                transactionAudit.DetailRequested += OpenTransactionAuditDetail;
            }

            if (viewModel is MonthlySummariesViewModel monthlySummaries)
            {
                monthlySummaries.MonthSelected += OpenAccountingEntriesForMonth;
            }

            if (notificationFocus is { } focus && viewModel is INotificationFocusTarget focusTarget)
                focusTarget.FocusOn(focus.TargetType, focus.TargetId);

            _previousPage = CurrentPage;
            _previousPageLabel = _currentPageLabel;
            CurrentPage = viewModel;
            CurrentPageLabel = pageLabel;
            ActiveItem = pageLabel;
            StartPageInitialization(viewModel);
            return;
        }

        // No page is mapped to this label: keep the current page and nav highlight instead of showing nothing.
        AppLog.WriteInformation($"Navigation to page '{pageLabel}' ignored because no page is registered for it.");
    }

    // Session routes carry session identity independently of any selected row or date filter.
    private void OpenSessionPage(string page, long? sessionId)
    {
        if (_navigationService.GetPageViewModel(page) is not SessionPageViewModel next) return;
        next.SessionId = sessionId;
        next.NavigateRequested += OpenSessionPage;
        _previousPage = CurrentPage;
        _previousPageLabel = _currentPageLabel;
        CurrentPage = next;
        CurrentPageLabel = page;
        ActiveItem = PageNames.CashReconciliation;
        StartPageInitialization(next);
    }

    // Operation routes carry explicit IDs and preserve the originating page instance and filters.
    private async void OpenReconciliationOperation(ReconciliationRoute route)
    {
        if (CurrentPage is ReconciliationProposalEditorViewModel editor && !await editor.ConfirmLeaveAsync()) return;
        if (_navigationService.GetPageViewModel(route.Page) is not ReconciliationOperationViewModel next) return;
        next.SetRoute(route);
        next.NavigateRequested += OpenReconciliationOperation;
        _previousPage = CurrentPage;
        _previousPageLabel = _currentPageLabel;
        CurrentPage = next;
        CurrentPageLabel = route.Page;
        ActiveItem = route.Page is PageNames.ReconciliationProposalEditor or PageNames.CashProposalEditor
            ? PageNames.AssignedReconciliationTasks : route.Page;
        StartPageInitialization(next);
    }

    // Opens the Accounting Entries page already filtered to the month clicked on the Monthly Summaries page.
    private void OpenAccountingEntriesForMonth(int year, int month)
    {
        if (_navigationService.GetPageViewModel(PageNames.AccountingEntries) is not AccountingEntriesViewModel entries)
        {
            return;
        }

        _previousPage = CurrentPage;
        _previousPageLabel = _currentPageLabel;
        CurrentPage = entries;
        CurrentPageLabel = PageNames.AccountingEntries;
        ActiveItem = PageNames.AccountingEntries;
        // The month replaces the normal first load, so the page opens with that month's entries only.
        StartPageInitialization(entries, cancellationToken => entries.LoadMonthAsync(year, month, cancellationToken));
    }

    private void OpenGlAccountDetail(long accountId)
    {
        if (_navigationService.GetPageViewModel(PageNames.GLAccountDetail) is not GLAccountDetailViewModel detailViewModel)
        {
            return;
        }

        detailViewModel.SetAccountId(accountId);
        detailViewModel.BackRequested += ReturnFromGlAccountDetail;
        _previousPage = CurrentPage;
        _previousPageLabel = _currentPageLabel;
        CurrentPage = detailViewModel;
        CurrentPageLabel = PageNames.GLAccountDetail;
        StartPageInitialization(detailViewModel);
    }

    private void ReturnFromGlAccountDetail()
    {
        if (_previousPage is null || string.IsNullOrWhiteSpace(_previousPageLabel))
        {
            return;
        }

        CurrentPage = _previousPage;
        CurrentPageLabel = _previousPageLabel;
        ActiveItem = _previousPageLabel;
        _previousPage = null;
        _previousPageLabel = string.Empty;
    }

    /// <summary>Restores the last page known to have been usable after a dispatcher failure.</summary>
    public bool TryRecoverFromUnhandledException()
    {
        try
        {
            if (CurrentPage is AccountManagementViewModel accountManagement && accountManagement.IsCreateScreen)
            {
                accountManagement.RecoverToListAfterUnexpectedError(
                    "An unexpected error interrupted account creation. The account list has been restored.");
                AppLog.WriteInformation("Recovered from an account creation screen error to the account list.");
                return true;
            }

            if (_previousPage is not null && !string.IsNullOrWhiteSpace(_previousPageLabel))
            {
                CurrentPage = _previousPage;
                CurrentPageLabel = _previousPageLabel;
                ActiveItem = _previousPageLabel;
                AppLog.WriteInformation($"Recovered navigation to previous page '{_previousPageLabel}'.");
                return true;
            }

            var fallback = NavBar.Items.FirstOrDefault(item => item.Label != _currentPageLabel);
            if (fallback is null)
            {
                return false;
            }

            var fallbackViewModel = _navigationService.GetPageViewModel(fallback.Label);
            if (fallbackViewModel is null)
            {
                return false;
            }

            CurrentPage = fallbackViewModel;
            CurrentPageLabel = fallback.Label;
            ActiveItem = fallback.Label;
            AppLog.WriteInformation($"Recovered navigation to fallback page '{fallback.Label}'.");
            return true;
        }
        catch (Exception recoveryException)
        {
            AppLog.WriteError("Could not recover navigation after an unhandled UI exception.", recoveryException);
            return false;
        }
    }

    /// <summary>
    /// Runs <see cref="IAsyncInitializable.InitializeAsync"/> for the page just opened, and cancels
    /// any loading still running for the page the user navigated away from.
    /// </summary>
    // async void is intentional: this is fired from a navigation command, and an unexpected
    // exception must surface instead of being silently lost in an unobserved Task.
    // initializeOverride replaces the page's own InitializeAsync when the page must open in a specific state.
    private async void StartPageInitialization(object page, Func<CancellationToken, Task>? initializeOverride = null)
    {
        _pageInitializationCancellation?.Cancel();
        _pageInitializationCancellation = null;

        if (initializeOverride is null && page is not IAsyncInitializable)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _pageInitializationCancellation = cancellation;

        try
        {
            await (initializeOverride?.Invoke(cancellation.Token) ?? ((IAsyncInitializable)page).InitializeAsync(cancellation.Token));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The user left the page before it finished loading; nothing to report.
        }
        finally
        {
            if (ReferenceEquals(_pageInitializationCancellation, cancellation))
            {
                _pageInitializationCancellation = null;
            }
        }
    }

    /// <summary>
    /// Stops the shell when the session ends: cancels the current page's loading and background loops (e.g. the
    /// User Management presence refresh) so they never keep calling the server with the next user's token, and
    /// detaches the logout and navigation handlers so this shell can no longer act.
    /// </summary>
    public void Shutdown()
    {
        // StartPageInitialization owns and disposes the source; cancelling ends the page's awaited work.
        _pageInitializationCancellation?.Cancel();
        _pageInitializationCancellation = null;

        OnLogoutRequested = null;
        _scheduledJobFailures.EndOfDayRequested -= OpenEndOfDay;
        _scheduledJobFailures.Dispose();
        _notifications.OpenRequested -= OpenNotificationTarget;
        _notifications.Dispose();
        _cashSessionContext.PropertyChanged -= OnCashSessionContextPropertyChanged;
        NavBar.NavigateCommand = null;
        if (CurrentPage is GLAccountDetailViewModel detailViewModel)
        {
            detailViewModel.BackRequested -= ReturnFromGlAccountDetail;
        }
        if (CurrentPage is TransactionAuditDetailViewModel auditDetail)
        {
            auditDetail.BackRequested -= ReturnFromTransactionAuditDetail;
        }
    }

    private void OpenEndOfDay() => NavigateToPage(PageNames.EndOfDay);

    /// <summary>Opens the page a clicked notification refers to, with its record selected when the page supports it.</summary>
    private void OpenNotificationTarget(DTOs.Notifications.NotificationResponse notification)
    {
        var route = NotificationNavigation.Resolve(notification.TargetType, _authContext.PermissionFlags);
        if (route is null)
        {
            AppLog.WriteInformation($"Notification {notification.Id} has unknown target '{notification.TargetType}'.");
            return;
        }

        // The sidebar hides pages the user cannot use; a notification must not bypass that.
        if (!route.IsAllowed)
        {
            _notifications.ShowMessage(MessageCode.NotificationTargetNotPermitted);
            return;
        }

        // Session detail is a routed child page that takes the session id directly.
        if (route.Page == PageNames.SessionDetail && notification.TargetId.HasValue)
        {
            OpenSessionPage(PageNames.SessionDetail, notification.TargetId);
            return;
        }

        if (notification.TargetId.HasValue)
            _pendingNotificationFocus = (notification.TargetType, notification.TargetId.Value);
        NavigateToPage(route.Page);
    }

    /// <summary>Checks the signed-in officer's current business-date teller session and routes accordingly.</summary>
    private async void CheckOfficerCashSessionAsync()
    {
        try
        {
            var sessions = await _cashOperationsService.GetSessionsAsync(null, CancellationToken.None);
            var hasOpenSession = sessions.Any(session => session.PositionType == "Teller" && session.Status == "Open");
            _cashSessionContext.SetStatus(hasOpenSession);
            if (hasOpenSession && CurrentPage is SessionManagementViewModel)
                NavigateToPage(GetDefaultPageForRole());
        }
        catch (AppException exception)
        {
            _cashSessionContext.SetStatus(false);
            AppLog.WriteInformation($"Could not verify the officer cash session at startup: {exception.Message}");
        }
    }

    private bool IsOfficer => string.Equals(_authContext.Role, "officer", StringComparison.OrdinalIgnoreCase);

    // Asks the server which settings this role may edit and shows My Preferences only when there is at least one.
    // A failure leaves the item hidden: the screen is optional and must never block sign-in.
    private async void LoadPersonalPreferencesAvailabilityAsync()
    {
        try
        {
            var preferences = await _personalPreferenceService.GetEditablePreferencesAsync(CancellationToken.None);
            _hasPersonalPreferences = preferences.Count > 0;
            NavBar.SetPersonalPreferencesAvailable(_hasPersonalPreferences);
        }
        catch (AppException exception)
        {
            LogError("Could not load personal preferences availability.", exception);
        }
    }

    // Lets themed action buttons react immediately when the officer's cash-session state changes.
    private void OnCashSessionContextPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OfficerCashSessionContext.HasOpenSession))
            OnPropertyChanged(nameof(IsOfficerWriteDisabled));
    }

    /// <summary>
    /// Updates user information in the NavBar from AuthContext.
    /// </summary>
    private void UpdateUserInfo()
    {
        if (!_authContext.IsAuthenticated)
            return;

        NavBar.UserName = _authContext.FullName ?? _authContext.Username ?? "Unknown User";
        NavBar.UserRole = FormatRole(_authContext.Role ?? "Unknown Role");
        NavBar.UserInitials = GetInitials(_authContext.FullName ?? _authContext.Username ?? "Unknown");
        
        // Rebuild navigation items based on permissions
        NavBar.BuildNavigationItems(_authContext.PermissionFlags);
    }

    /// <summary>
    /// Gets the default page for the current user's role.
    /// </summary>
    private string GetDefaultPageForRole()
    {
        var flags = _authContext.PermissionFlags;
        
        // Prioritize pages based on role and permissions
        if (flags.CanManageUsers)
            return PageNames.UserManagement;
        if (flags.CanManageCustomers)
            return PageNames.CustomerManagement;
        if (flags.CanManageAccounts)
            return PageNames.AccountManagement;
        if (flags.CanViewTransactions)
            return PageNames.Transactions;
        if (flags.CanApproveEndOfDay)
            return PageNames.EndOfDay;
        if (flags.CanAccessAccounting)
            return PageNames.GeneralLedger;
        if (flags.CanViewAudit)
            return PageNames.TransactionAudit;
        
        // Fall back to the first tab the user is allowed to see, never a page they lack permission for.
        return NavBar.Items.FirstOrDefault()?.Label ?? string.Empty;
    }

    /// <summary>
    /// Formats role name for display.
    /// </summary>
    private static string FormatRole(string role)
    {
        return role switch
        {
            "manager" => "Branch Manager",
            "officer" => "Banking Officer",
            "auditor" => "Auditor",
            _ => role
        };
    }

    /// <summary>
    /// Gets user initials from their name.
    /// </summary>
    private static string GetInitials(string name)
    {
        if (string.IsNullOrEmpty(name))
            return "??";

        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return "??";

        if (parts.Length == 1)
            return parts[0].Length >= 2 
                ? parts[0].Substring(0, 2).ToUpper() 
                : parts[0].ToUpper();

        return (parts[0][0].ToString() + parts[^1][0].ToString()).ToUpper();
    }

    /// <summary>
    /// Opens a separately rendered audit-detail page for the selected transaction.
    /// </summary>
    private void OpenTransactionAuditDetail(
        TransactionAuditDetailViewModel detailViewModel)
    {
        detailViewModel.BackRequested += ReturnFromTransactionAuditDetail;

        _previousPage = CurrentPage;
        _previousPageLabel = _currentPageLabel;

        CurrentPage = detailViewModel;
        CurrentPageLabel = PageNames.TransactionAuditDetail;

        // Keep Transaction Audit highlighted in the sidebar because
        // the detail page belongs to that feature.
        ActiveItem = PageNames.TransactionAudit;
    }
    /// <summary>
    /// Returns from transaction audit detail to the audit transaction list.
    /// </summary>
    private void ReturnFromTransactionAuditDetail()
    {
        if (CurrentPage is TransactionAuditDetailViewModel detailViewModel)
        {
            detailViewModel.BackRequested -= ReturnFromTransactionAuditDetail;
        }

        if (_previousPage is null ||
            string.IsNullOrWhiteSpace(_previousPageLabel))
        {
            return;
        }

        CurrentPage = _previousPage;
        CurrentPageLabel = _previousPageLabel;
        ActiveItem = PageNames.TransactionAudit;

        _previousPage = null;
        _previousPageLabel = string.Empty;
    }
}
