using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using bams.desktop.Commands;
using bams.desktop.DTOs.Accounts;
using bams.desktop.DTOs.Customers;
using bams.desktop.Exceptions;
using bams.desktop.Services;
using bams.desktop.Utils;
using bams.desktop.ViewModels;

namespace bams.desktop.ViewModels.Pages;

/// <summary>
/// Coordinates account list, creation, and detail screens under Account Management.
/// </summary>
public sealed class AccountManagementViewModel : ViewModelBase, IAsyncInitializable
{
    private readonly IAccountManagementService _accountService;
    private readonly IDialogService _dialogService;
    private CancellationTokenSource? _interestRulesRequest;
    private string _screen = "List";
    private string _searchText = string.Empty;
    private string? _selectedStatus;
    private AccountTypeResponse? _selectedFilterType;
    private AccountTypeResponse? _selectedCreateType;
    private AccountResponse? _selectedAccount;
    private string _errorMessage = string.Empty;
    private string _infoMessage = string.Empty;
    private string _openingBalance = "0";
    private string _holderNrc1 = string.Empty;
    private string _holderNrc2 = string.Empty;
    private string _ownershipPercentage1 = "100";
    private string _ownershipPercentage2 = "0";
    private string _signingRule = string.Empty;
    private bool _isSharedAccount;
    private long? _payoutAccountId;
    private InterestRateRuleResponse? _selectedInterestRateRule;
    private string _renewalInstruction = "AtMaturity";
    private bool _calculateFromCurrent;
    private bool _isBusy;
    private bool _hasMore;
    private string? _nextCursor;
    private int _pageNumber = 1;
    private readonly List<string?> _pageCursors = [null];
    private int _createStep = 1;
    private int _maxCreateStepReached = 1;
    private CustomerLookupResponse? _holder1;
    private CustomerLookupResponse? _holder2;
    private bool _showStatusDialog;
    private string? _statusToApply;
    private string _statusReason = string.Empty;
    private AccountOpeningOptionsResponse? _openingOptions;
    private int _holderRevision;
    private object? _currentAccountPage;
    private bool _isLoadingTransactions;
    private bool _isLoadingStatusHistory;
    private bool _isLoadingInterestAccruals;
    private string? _transactionsErrorMessage;
    private string? _statusHistoryErrorMessage;
    private string? _interestAccrualsErrorMessage;

    public AccountManagementViewModel(IAccountManagementService accountService, IDialogService dialogService)
    {
        _accountService = accountService;
        _dialogService = dialogService;
        ListPage = new AccountListPageViewModel(this);
        CreatePage = new AccountCreatePageViewModel(this);
        DetailPage = new AccountDetailPageViewModel(this);
        _currentAccountPage = ListPage;
        SearchAccountsCommand = new AsyncRelayCommand(() => LoadAccountsAsync(false), () => !IsBusy);
        LoadMoreCommand = new AsyncRelayCommand(() => LoadAccountsAsync(true), () => HasMore && !IsBusy);
        PreviousPageCommand = new AsyncRelayCommand(() => ChangePageAsync(-1), () => PageNumber > 1 && !IsBusy);
        NextPageCommand = new AsyncRelayCommand(() => ChangePageAsync(1), () => HasMore && !IsBusy);
        OpenCreateCommand = new RelayCommand(_ => ShowCreate());
        BackToListCommand = new RelayCommand(_ => ShowList());
        OpenAccountCommand = new AsyncRelayCommand(
            parameter => OpenAccountAsync(parameter),
            parameter => parameter is AccountSummaryResponse && !IsBusy);
        CreateAccountCommand = new AsyncRelayCommand(CreateAccountAsync, () => !IsBusy);
        ContinueCreateStepCommand = new AsyncRelayCommand(ContinueCreateStepAsync, CanContinueCreateStep);
        BackCreateStepCommand = new RelayCommand(_ => MoveToCreateStep(Math.Max(1, CreateStep - 1), "Previous step button"));
        GoToCreateStepCommand = new RelayCommand(NavigateToCreateStep, CanNavigateToCreateStep);
        AddRefererInputCommand = new RelayCommand(_ => RefererInputs.Add(new AccountRefererInputViewModel()));
        RemoveRefererInputCommand = new RelayCommand(RemoveRefererInput);
        LookupCustomersCommand = new AsyncRelayCommand(LookupCustomersAsync);
        OpenStatusDialogCommand = new AsyncRelayCommand(OpenStatusDialogAsync, parameter => !IsBusy && IsStatusActionAvailable(parameter));
        CancelStatusDialogCommand = new RelayCommand(_ => ShowStatusDialog = false);
        ApplyStatusCommand = new AsyncRelayCommand(ApplyStatusAsync);
        SuspendAccountCommand = new AsyncRelayCommand(SuspendAccountAsync, parameter => !IsBusy && parameter is AccountSummaryResponse summary && summary.Status is "Active" or "Dormant");
    }

    public string PageTitle => "Account Management";
    public string PageDescription => "Open accounts and view account records";
    public ObservableCollection<AccountSummaryResponse> Accounts { get; } = [];
    public ObservableCollection<AccountTypeResponse> AccountTypes { get; } = [];
    public ObservableCollection<AccountDocumentInputViewModel> RequiredDocumentInputs { get; } = [];
    public IReadOnlyList<string> StatusOptions { get; } = ["All statuses", "Active", "Dormant", "Suspended", "Closed", "Frozen"];
    public IReadOnlyList<string> RenewalInstructions { get; } = ["NoRenewal", "PrincipalOnly", "PrincipalAndInterest"];

    public AsyncRelayCommand SearchAccountsCommand { get; }
    public AsyncRelayCommand LoadMoreCommand { get; }
    public AsyncRelayCommand PreviousPageCommand { get; }
    public AsyncRelayCommand NextPageCommand { get; }
    public AsyncRelayCommand ContinueCreateStepCommand { get; }
    public RelayCommand BackCreateStepCommand { get; }
    public AsyncRelayCommand LookupCustomersCommand { get; }
    public AsyncRelayCommand OpenStatusDialogCommand { get; }
    public RelayCommand CancelStatusDialogCommand { get; }
    public AsyncRelayCommand ApplyStatusCommand { get; }
    public AsyncRelayCommand SuspendAccountCommand { get; }
    public RelayCommand OpenCreateCommand { get; }
    public RelayCommand BackToListCommand { get; }
    public AsyncRelayCommand OpenAccountCommand { get; }
    public AsyncRelayCommand CreateAccountCommand { get; }
    public RelayCommand AddRefererInputCommand { get; }
    public RelayCommand RemoveRefererInputCommand { get; }

    public string Screen { get => _screen; private set => SetProperty(ref _screen, value); }
    public bool IsListScreen => Screen == "List";
    public bool IsCreateScreen => Screen == "Create";
    public bool IsDetailScreen => Screen == "Detail";
    public int CreateStep { get => _createStep; private set { if (SetProperty(ref _createStep, value)) { OnPropertyChanged(nameof(CreateStepTitle)); OnPropertyChanged(nameof(IsStep1)); OnPropertyChanged(nameof(IsStep2)); OnPropertyChanged(nameof(IsStep3)); OnPropertyChanged(nameof(IsStep4)); OnPropertyChanged(nameof(IsStep5)); OnPropertyChanged(nameof(IsNotStep5)); NotifyStepperState(); ContinueCreateStepCommand.RaiseCanExecuteChanged(); } } }
    public int MaxCreateStepReached
    {
        get => _maxCreateStepReached;
        private set
        {
            if (SetProperty(ref _maxCreateStepReached, value))
            {
                NotifyStepperState();
                GoToCreateStepCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public string Step1Label => GetStepperLabel(1, "Choose Ownership");
    public string Step2Label => GetStepperLabel(2, "Customer Select");
    public string Step3Label => GetStepperLabel(3, "Account Type");
    public string Step4Label => GetStepperLabel(4, "Documents & Settings");
    public string Step5Label => GetStepperLabel(5, "Create Account");
    public System.Windows.Media.Brush Step1Foreground => GetStepperForeground(1);
    public System.Windows.Media.Brush Step2Foreground => GetStepperForeground(2);
    public System.Windows.Media.Brush Step3Foreground => GetStepperForeground(3);
    public System.Windows.Media.Brush Step4Foreground => GetStepperForeground(4);
    public System.Windows.Media.Brush Step5Foreground => GetStepperForeground(5);
    public System.Windows.Media.Brush Step1Background => GetStepperBackground(1);
    public System.Windows.Media.Brush Step2Background => GetStepperBackground(2);
    public System.Windows.Media.Brush Step3Background => GetStepperBackground(3);
    public System.Windows.Media.Brush Step4Background => GetStepperBackground(4);
    public System.Windows.Media.Brush Step5Background => GetStepperBackground(5);
    public string CreateStepTitle => CreateStep switch { 1 => "Ownership", 2 => "Customer holders", 3 => "Account type", 4 => "Documents and settings", _ => "Review and create" };
    public bool IsStep1 => CreateStep == 1;
    public bool IsStep2 => CreateStep == 2;
    public bool IsStep3 => CreateStep == 3;
    public bool IsStep4 => CreateStep == 4;
    public bool IsStep5 => CreateStep == 5;
    public bool IsNotStep5 => CreateStep != 5;
    public int PageNumber { get => _pageNumber; private set { if (SetProperty(ref _pageNumber, value)) { PreviousPageCommand.RaiseCanExecuteChanged(); OnPropertyChanged(nameof(PageLabel)); } } }
    public string PageLabel => $"Page {PageNumber}";
    public CustomerLookupResponse? Holder1 { get => _holder1; private set { if (SetProperty(ref _holder1, value)) { UpdateRequiredRefererInputs(); LockStepsAfterCurrent(); PayoutAccounts.Clear(); PayoutAccountId = null; ContinueCreateStepCommand.RaiseCanExecuteChanged(); } } }
    public CustomerLookupResponse? Holder2 { get => _holder2; private set { if (SetProperty(ref _holder2, value)) { UpdateRequiredRefererInputs(); LockStepsAfterCurrent(); ContinueCreateStepCommand.RaiseCanExecuteChanged(); } } }
    public ObservableCollection<AccountTypeResponse> EligibleAccountTypes { get; } = [];
    public ObservableCollection<OwnedAccountOptionResponse> PayoutAccounts { get; } = [];
    public ObservableCollection<AccountTypeRequiredDocumentResponse> RequiredDocuments { get; } = [];
    public ObservableCollection<AccountTransactionDetailResponse> AccountTransactions { get; } = [];
    public ObservableCollection<AccountStatusHistoryResponse> AccountStatusHistory { get; } = [];
    public ObservableCollection<InterestAccrualResponse> InterestAccruals { get; } = [];
    public bool IsLoadingTransactions { get => _isLoadingTransactions; private set { if (SetProperty(ref _isLoadingTransactions, value)) { OnPropertyChanged(nameof(TransactionsSectionMessage)); OnPropertyChanged(nameof(ShowTransactionsSectionMessage)); } } }
    public bool IsLoadingStatusHistory { get => _isLoadingStatusHistory; private set { if (SetProperty(ref _isLoadingStatusHistory, value)) { OnPropertyChanged(nameof(StatusHistorySectionMessage)); OnPropertyChanged(nameof(ShowStatusHistorySectionMessage)); } } }
    public bool IsLoadingInterestAccruals { get => _isLoadingInterestAccruals; private set { if (SetProperty(ref _isLoadingInterestAccruals, value)) { OnPropertyChanged(nameof(InterestAccrualsSectionMessage)); OnPropertyChanged(nameof(ShowInterestAccrualsSectionMessage)); } } }
    public string? TransactionsErrorMessage { get => _transactionsErrorMessage; private set { if (SetProperty(ref _transactionsErrorMessage, value)) { OnPropertyChanged(nameof(TransactionsSectionMessage)); OnPropertyChanged(nameof(ShowTransactionsSectionMessage)); } } }
    public string? StatusHistoryErrorMessage { get => _statusHistoryErrorMessage; private set { if (SetProperty(ref _statusHistoryErrorMessage, value)) { OnPropertyChanged(nameof(StatusHistorySectionMessage)); OnPropertyChanged(nameof(ShowStatusHistorySectionMessage)); } } }
    public string? InterestAccrualsErrorMessage { get => _interestAccrualsErrorMessage; private set { if (SetProperty(ref _interestAccrualsErrorMessage, value)) { OnPropertyChanged(nameof(InterestAccrualsSectionMessage)); OnPropertyChanged(nameof(ShowInterestAccrualsSectionMessage)); } } }
    public string TransactionsSectionMessage => IsLoadingTransactions ? "Loading transactions…" : TransactionsErrorMessage ?? (AccountTransactions.Count == 0 ? "No transactions have been recorded for this account yet." : string.Empty);
    public string StatusHistorySectionMessage => IsLoadingStatusHistory ? "Loading status history…" : StatusHistoryErrorMessage ?? (AccountStatusHistory.Count == 0 ? "No status changes have been recorded for this account yet." : string.Empty);
    public string InterestAccrualsSectionMessage => IsLoadingInterestAccruals ? "Loading interest accruals…" : InterestAccrualsErrorMessage ?? (InterestAccruals.Count == 0 ? "No interest accruals have been recorded for this account yet." : string.Empty);
    public bool ShowTransactionsSectionMessage => IsLoadingTransactions || TransactionsErrorMessage is not null || AccountTransactions.Count == 0;
    public bool ShowStatusHistorySectionMessage => IsLoadingStatusHistory || StatusHistoryErrorMessage is not null || AccountStatusHistory.Count == 0;
    public bool ShowInterestAccrualsSectionMessage => IsLoadingInterestAccruals || InterestAccrualsErrorMessage is not null || InterestAccruals.Count == 0;
    public ObservableCollection<AccountRefererInputViewModel> RefererInputs { get; } = [];
    public int RequiredRefererCount => SelectedCreateType is null ? 0 :
        CountRequiredReferers(Holder1) + (IsSharedAccount ? CountRequiredReferers(Holder2) : 0);
    public IReadOnlyList<string> StatusChangeOptions => SelectedAccount?.Status switch
    {
        "Active" => ["Frozen"],
        "Dormant" => ["Active", "Frozen"],
        "Suspended" or "Frozen" => ["Active"],
        _ => []
    };
    public bool ShowStatusDialog { get => _showStatusDialog; private set => SetProperty(ref _showStatusDialog, value); }
    public string? StatusToApply { get => _statusToApply; set => SetProperty(ref _statusToApply, value); }
    public string StatusReason { get => _statusReason; set => SetProperty(ref _statusReason, value); }
    public string SearchText { get => _searchText; set => SetProperty(ref _searchText, value); }
    public string? SelectedStatus { get => _selectedStatus; set => SetProperty(ref _selectedStatus, value); }
    public AccountTypeResponse? SelectedFilterType { get => _selectedFilterType; set => SetProperty(ref _selectedFilterType, value); }
    public AccountTypeResponse? SelectedCreateType
    {
        get => _selectedCreateType;
        set
        {
            if (SetProperty(ref _selectedCreateType, value))
            {
                OnPropertyChanged(nameof(IsFixedDeposit));
                OnPropertyChanged(nameof(RequiredRefererCount));
                UpdateRequiredRefererInputs();
                LoadRequiredDocumentInputs(value?.Id);
                PayoutAccountId = null;
                _ = LoadInterestRateRulesAsync(value?.Id);
                LockStepsAfterCurrent();
                ContinueCreateStepCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public bool IsFixedDeposit => SelectedCreateType?.IsFixedDeposit == true;
    public ObservableCollection<InterestRateRuleResponse> InterestRateRules { get; } = [];
    public InterestRateRuleResponse? SelectedInterestRateRule
    {
        get => _selectedInterestRateRule;
        set
        {
            if (SetProperty(ref _selectedInterestRateRule, value))
            {
                ContinueCreateStepCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public AccountListPageViewModel ListPage { get; }
    public AccountCreatePageViewModel CreatePage { get; }
    public AccountDetailPageViewModel DetailPage { get; }
    public object? CurrentAccountPage { get => _currentAccountPage; private set => SetProperty(ref _currentAccountPage, value); }
    public RelayCommand GoToCreateStepCommand { get; }

    // Changes the embedded account page while retaining this workflow's list and draft state.
    public void NavigateToList() => CurrentAccountPage = ListPage;
    public void NavigateToCreate() => CurrentAccountPage = CreatePage;
    public void NavigateToDetail() => CurrentAccountPage = DetailPage;
    public void RecoverToListAfterUnexpectedError(string message)
    {
        ErrorMessage = message;
        NavigateToList();
        Screen = "List";
        NotifyScreenChanged();
    }
    public void NavigateToCreateStep(object? step)
    {
        if (!int.TryParse(step?.ToString(), out var value) || value is < 1 or > 5)
        {
            AppLog.WriteInformation($"Account creation stepper ignored invalid step parameter '{step ?? "null"}'.");
            return;
        }

        if (value > MaxCreateStepReached)
        {
            AppLog.WriteInformation($"Account creation stepper blocked navigation from step {CreateStep} to locked step {value}; highest unlocked step is {MaxCreateStepReached}.");
            return;
        }

        if (value > CreateStep && !ValidateOpeningSteps(CreateStep, value - 1)) return;
        MoveToCreateStep(value, "Stepper click");
    }

    private bool CanNavigateToCreateStep(object? step) =>
        int.TryParse(step?.ToString(), out var value) && value is >= 1 and <= 5 && value <= MaxCreateStepReached;

    private void MoveToCreateStep(int step, string source)
    {
        OpeningErrors.Clear();
        ErrorMessage = string.Empty;
        var previous = CreateStep;
        CreateStep = step;
        AppLog.WriteInformation($"Account creation step changed. Source={source}, From={previous}, To={CreateStep}, HighestUnlocked={MaxCreateStepReached}.");
    }

    // An earlier choice (ownership, holders, account type) changed, so the later steps were validated against
    // stale data: lock them again so the user has to continue through each one, including the document check.
    private void LockStepsAfterCurrent()
    {
        MaxCreateStepReached = Math.Min(MaxCreateStepReached, CreateStep);
    }

    // True when two NRC entries name different people (ignores surrounding spaces and letter case).
    private static bool IsDifferentNrc(string? previous, string? current) =>
        !string.Equals(previous?.Trim(), current?.Trim(), StringComparison.OrdinalIgnoreCase);

    private void AdvanceCreateStep(int nextStep)
    {
        MaxCreateStepReached = Math.Max(MaxCreateStepReached, nextStep);
        MoveToCreateStep(nextStep, "Continue after validation");
    }

    private static string GetStepperLabel(int step, string title) => $"{step}. {title}";

    private System.Windows.Media.Brush GetStepperForeground(int step)
    {
        var resourceKey = step < CreateStep
            ? "SuccessBrush"
            : step == CreateStep
                ? "PrimaryBrush"
                : "MutedForegroundBrush";
        return System.Windows.Application.Current?.TryFindResource(resourceKey) as System.Windows.Media.Brush
            ?? System.Windows.Media.Brushes.Gray;
    }

    private System.Windows.Media.Brush GetStepperBackground(int step) =>
        step < CreateStep
            ? System.Windows.Application.Current?.TryFindResource("SuccessSoftBrush") as System.Windows.Media.Brush
                ?? System.Windows.Media.Brushes.Transparent
            : System.Windows.Media.Brushes.Transparent;

    private void NotifyStepperState()
    {
        OnPropertyChanged(nameof(Step1Label));
        OnPropertyChanged(nameof(Step2Label));
        OnPropertyChanged(nameof(Step3Label));
        OnPropertyChanged(nameof(Step4Label));
        OnPropertyChanged(nameof(Step5Label));
        OnPropertyChanged(nameof(Step1Foreground));
        OnPropertyChanged(nameof(Step2Foreground));
        OnPropertyChanged(nameof(Step3Foreground));
        OnPropertyChanged(nameof(Step4Foreground));
        OnPropertyChanged(nameof(Step5Foreground));
        OnPropertyChanged(nameof(Step1Background));
        OnPropertyChanged(nameof(Step2Background));
        OnPropertyChanged(nameof(Step3Background));
        OnPropertyChanged(nameof(Step4Background));
        OnPropertyChanged(nameof(Step5Background));
    }
    public bool IsLoadingInterestRateRules { get; private set; }
    public bool HasNoInterestRateRules => SelectedCreateType is not null && !IsLoadingInterestRateRules && InterestRateRules.Count == 0;
    public AccountResponse? SelectedAccount { get => _selectedAccount; private set { if (SetProperty(ref _selectedAccount, value)) OnPropertyChanged(nameof(StatusChangeOptions)); } }
    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(ToastMessage));
                OnPropertyChanged(nameof(HasErrorNotification));
            }
        }
    }
    public string InfoMessage
    {
        get => _infoMessage;
        private set
        {
            if (SetProperty(ref _infoMessage, value))
            {
                OnPropertyChanged(nameof(ToastMessage));
            }
        }
    }
    public string ToastMessage => !string.IsNullOrWhiteSpace(ErrorMessage) ? ErrorMessage : InfoMessage;
    public bool HasErrorNotification => !string.IsNullOrWhiteSpace(ErrorMessage);
    public string OpeningBalance { get => _openingBalance; set => SetProperty(ref _openingBalance, value); }
    public string HolderNrc1
    {
        get => _holderNrc1;
        set
        {
            var previous = _holderNrc1;
            if (SetProperty(ref _holderNrc1, value) && IsDifferentNrc(previous, value))
            {
                // The looked-up customer belonged to the old NRC; it must be looked up again.
                Holder1 = null;
                InvalidateOpeningDocuments();
            }
        }
    }
    public string HolderNrc2
    {
        get => _holderNrc2;
        set
        {
            var previous = _holderNrc2;
            if (SetProperty(ref _holderNrc2, value) && IsDifferentNrc(previous, value))
            {
                // The looked-up customer belonged to the old NRC; it must be looked up again.
                Holder2 = null;
                InvalidateOpeningDocuments();
            }
        }
    }
    public string OwnershipPercentage1 { get => _ownershipPercentage1; set => SetProperty(ref _ownershipPercentage1, value); }
    public string OwnershipPercentage2 { get => _ownershipPercentage2; set => SetProperty(ref _ownershipPercentage2, value); }
    public string SigningRule { get => _signingRule; set => SetProperty(ref _signingRule, value); }
    public bool IsSharedAccount { get => _isSharedAccount; set { if (SetProperty(ref _isSharedAccount, value)) { InvalidateOpeningDocuments(); OnPropertyChanged(nameof(IsIndividualAccount)); LockStepsAfterCurrent(); ContinueCreateStepCommand.RaiseCanExecuteChanged(); } } }
    public bool IsIndividualAccount { get => !IsSharedAccount; set { if (value) IsSharedAccount = false; } }
    public long? PayoutAccountId
    {
        get => _payoutAccountId;
        set
        {
            if (SetProperty(ref _payoutAccountId, value))
            {
                ContinueCreateStepCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public string RenewalInstruction { get => _renewalInstruction; set => SetProperty(ref _renewalInstruction, value); }
    public bool CalculateFromCurrent { get => _calculateFromCurrent; set => SetProperty(ref _calculateFromCurrent, value); }
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SearchAccountsCommand.RaiseCanExecuteChanged();
                LoadMoreCommand.RaiseCanExecuteChanged();
                CreateAccountCommand.RaiseCanExecuteChanged();
                OpenAccountCommand.RaiseCanExecuteChanged();
                PreviousPageCommand.RaiseCanExecuteChanged();
                NextPageCommand.RaiseCanExecuteChanged();
                OpenStatusDialogCommand.RaiseCanExecuteChanged();
                SuspendAccountCommand.RaiseCanExecuteChanged();
                ContinueCreateStepCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public bool HasMore
    {
        get => _hasMore;
        private set
        {
            if (SetProperty(ref _hasMore, value))
            {
                LoadMoreCommand.RaiseCanExecuteChanged();
                NextPageCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await RunBusyAsync(async () =>
        {
            var types = await _accountService.GetAccountTypesAsync(cancellationToken);
            AccountTypes.Clear();
            foreach (var type in types)
            {
                AccountTypes.Add(type);
            }
            await LoadAccountsCoreAsync(false, PageNumber, cancellationToken);
            if (IsDetailScreen && SelectedAccount is not null)
            {
                await LoadDetailCollectionsAsync(SelectedAccount.Id);
            }
        }, "Could not initialize account management.", cancellationToken);
    }

    // A search starts again from page 1; "load more" appends the next page to the current rows.
    private async Task LoadAccountsAsync(bool append)
    {
        await RunBusyAsync(() => LoadAccountsCoreAsync(append, append ? PageNumber : 1, CancellationToken.None), "Could not load accounts.");
    }

    // Loads one page of accounts. The page number, cursors and rows change only after the server answers, so a
    // failed load (or one refused because another is still running) leaves the pager exactly as it was.
    private async Task LoadAccountsCoreAsync(bool append, int pageNumber, CancellationToken cancellationToken)
    {
        ErrorMessage = string.Empty;

        var status = SelectedStatus is "All statuses" ? null : SelectedStatus;
        var cursor = append ? _nextCursor : pageNumber == 1 ? null : _pageCursors[pageNumber - 1];
        var page = await _accountService.GetAccountsAsync(
            new AccountListCriteria(SearchText, SelectedFilterType?.Id, status, cursor, 10),
            cancellationToken);

        if (!append)
        {
            // Page 1 starts a fresh cursor trail (a new search or filter).
            if (pageNumber == 1)
            {
                _pageCursors.Clear();
                _pageCursors.Add(null);
            }

            PageNumber = pageNumber;
            Accounts.Clear();
        }

        foreach (var account in page.Items)
        {
            Accounts.Add(account);
        }

        _nextCursor = page.NextCursor;
        HasMore = page.HasMore;
        if (page.HasMore && _pageCursors.Count == PageNumber) _pageCursors.Add(page.NextCursor);
        InfoMessage = Accounts.Count == 0 ? "No accounts match these filters." : $"{PageLabel} · {Accounts.Count} account(s)";
        NextPageCommand.RaiseCanExecuteChanged();
    }

    // Moves one page back or forward; PageNumber is committed by the load only when it succeeds.
    private async Task ChangePageAsync(int direction)
    {
        if ((direction < 0 && PageNumber <= 1) || (direction > 0 && !HasMore))
        {
            return;
        }

        var targetPage = PageNumber + Math.Sign(direction);
        await RunBusyAsync(() => LoadAccountsCoreAsync(false, targetPage, CancellationToken.None), "Could not change account page.");
    }

    private void ShowCreate()
    {
        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;
        if (CreateStep == 0) CreateStep = 1;
        NavigateToCreate();
        Screen = "Create";
        NotifyScreenChanged();
    }

    private void ShowList()
    {
        ErrorMessage = string.Empty;
        InfoMessage = string.Empty;
        NavigateToList();
        Screen = "List";
        NotifyScreenChanged();
    }

    private async Task OpenAccountAsync(object? parameter)
    {
        if (parameter is not AccountSummaryResponse summary)
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            ErrorMessage = string.Empty;
            // The list uses InfoMessage for pagination status; don't carry that text into the detail toast.
            InfoMessage = string.Empty;
            SelectedAccount = await _accountService.GetAccountAsync(summary.Id, CancellationToken.None);
            ClearDetailCollections();
            Screen = "Detail";
            NavigateToDetail();
            NotifyScreenChanged();
            await LoadDetailCollectionsAsync(summary.Id);
        }, "Could not open the account details.");
    }

    private async Task CreateAccountAsync()
    {
        ErrorMessage = string.Empty;
        if (!IsStep5 || !ValidateOpeningSteps(1, 4)) return;

        var request = new CreateAccountCommand(
            SelectedCreateType!.Id,
            TryOptionalDecimal(OpeningBalance)!.Value,
            IsSharedAccount,
            NullIfBlank(HolderNrc1),
            IsSharedAccount ? NullIfBlank(HolderNrc2) : null,
            IsSharedAccount ? TryOptionalDecimal(OwnershipPercentage1) : null,
            IsSharedAccount ? TryOptionalDecimal(OwnershipPercentage2) : null,
            IsSharedAccount ? NullIfBlank(SigningRule) : null,
            RequiredDocumentInputs
                .Select(input => new AccountDocumentUpload(input.DocumentType, null, input.FilePath, input.SourceCustomerDocumentId))
                .ToArray(),
            IsFixedDeposit ? PayoutAccountId : null,
            IsFixedDeposit ? SelectedInterestRateRule?.Id : null,
            IsFixedDeposit ? RenewalInstruction : null,
            IsFixedDeposit ? CalculateFromCurrent : null,
            RefererInputs.Select(input => input.Nrc.Trim()).Where(nrc => nrc.Length > 0).ToArray());

        await RunBusyAsync(async () =>
        {
            try
            {
                SelectedAccount = await _accountService.CreateAccountAsync(request, CancellationToken.None);
            }
            catch (AppException exception)
            {
                if (exception.Code == MessageCode.ReusableAccountDocumentUnavailable)
                {
                    // Refresh stale document choices while keeping the rejection visible on review.
                    try
                    {
                        await RefreshOpeningDocumentsAsync();
                    }
                    catch (Exception refreshException)
                    {
                        LogException("Refresh account document availability", refreshException);
                    }
                }

                LogException("Create account", exception);
                foreach (string message in exception.Message.Split(
                    ['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    OpeningErrors.Add(message);
                return;
            }
            Screen = "Detail";
            NavigateToDetail();
            InfoMessage = "Account created successfully.";
            NotifyScreenChanged();
            try
            {
                await LoadDetailCollectionsAsync(SelectedAccount.Id);
            }
            catch (Exception exception)
            {
                LogException("Load account details after account creation", exception);
                InfoMessage = "Account created successfully.";
                ShowError("The account was created, but some detail records could not be loaded.");
            }
            ResetCreateForm();
            CreateStep = 1;
        }, "Could not create the account.", returnToListOnUnexpectedError: true);
    }

    private void ResetCreateForm()
    {
        Holder1 = null;
        Holder2 = null;
        _openingOptions = null;
        EligibleAccountTypes.Clear();
        PayoutAccounts.Clear();
        RequiredDocuments.Clear();
        SelectedCreateType = null;
        OpeningBalance = "0";
        HolderNrc1 = string.Empty;
        HolderNrc2 = string.Empty;
        OwnershipPercentage1 = "100";
        OwnershipPercentage2 = "0";
        SigningRule = string.Empty;
        IsSharedAccount = false;
        PayoutAccountId = null;
        SelectedInterestRateRule = null;
        RenewalInstruction = RenewalInstructions[0];
        CalculateFromCurrent = false;
        RequiredDocumentInputs.Clear();
        RefererInputs.Clear();
        MaxCreateStepReached = 1;
    }

    private async Task RunBusyAsync(
        Func<Task> action,
        string fallbackMessage,
        CancellationToken cancellationToken = default,
        bool returnToListOnUnexpectedError = false)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A caller-requested cancellation is expected and should not be presented as a failure.
        }
        catch (AppException exception)
        {
            ReportError(fallbackMessage, exception, exception.Message);
        }
        catch (IOException exception)
        {
            ReportError(fallbackMessage, exception, exception.Message);
        }
        catch (Exception exception)
        {
            ReportError(fallbackMessage, exception, fallbackMessage);
            if (returnToListOnUnexpectedError)
            {
                RecoverToListAfterUnexpectedError(fallbackMessage);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public ObservableCollection<string> OpeningErrors { get; } = [];

    private Task ContinueCreateStepAsync()
    {
        if (ValidateOpeningSteps(CreateStep, CreateStep))
            AdvanceCreateStep(CreateStep + 1);
        return Task.CompletedTask;
    }

    private bool CanContinueCreateStep() => !IsBusy && IsNotStep5;

    // Use the same local checks for Continue, forward tab clicks, and final submission.
    private bool ValidateOpeningSteps(int first, int last)
    {
        OpeningErrors.Clear();
        ErrorMessage = string.Empty;
        for (int step = first; step <= last; step++)
        {
            string[] errors = GetOpeningErrors(step).ToArray();
            if (errors.Length == 0) continue;
            MoveToCreateStep(step, "Validation");
            foreach (string error in errors) OpeningErrors.Add(error);
            return false;
        }
        return true;
    }

    private IEnumerable<string> GetOpeningErrors(int step)
    {
        // Ownership is a binary choice with Individual selected by default.
        if (step == 2)
        {
            if (string.IsNullOrWhiteSpace(HolderNrc1))
                yield return "Enter the primary holder's NRC or passport number.";
            if (IsSharedAccount)
            {
                if (string.IsNullOrWhiteSpace(HolderNrc2))
                    yield return "Enter the second holder's NRC or passport number.";
                else if (!IsDifferentNrc(HolderNrc1, HolderNrc2) || (Holder1 != null && Holder1.Id == Holder2?.Id))
                    yield return "Choose two different account holders.";
                decimal? first = TryOptionalDecimal(OwnershipPercentage1);
                decimal? second = TryOptionalDecimal(OwnershipPercentage2);
                if (first is null or <= 0 or > 100 || second is null or <= 0 or > 100)
                    yield return "Each ownership percentage must be greater than zero and at most 100.";
                else if (first + second != 100)
                    yield return "The ownership percentages must add up to 100.";
                if (SigningRule.Trim().Length > SigningRuleMaximumLength)
                    yield return $"The signing rule must be {SigningRuleMaximumLength} characters or fewer.";
            }

            if (Holder1 is null || (IsSharedAccount && Holder2 is null))
                yield return "Use Find customer(s) to look up each holder.";
            else if (!AreHoldersKycVerified())
                yield return "Each holder must have verified KYC.";
            else if (_openingOptions is null)
                yield return "Use Find customer(s) to load eligible account products.";
        }
        if (step == 3 && (SelectedCreateType is null || !EligibleAccountTypes.Contains(SelectedCreateType)))
            yield return "Choose an eligible account type.";
        if (step != 4) yield break;

        foreach (AccountDocumentInputViewModel input in RequiredDocumentInputs)
            if (input.GetUploadError(_openingOptions?.MaximumFileSizeBytes) is string error) yield return error;

        string[] nrcs = RefererInputs.Select(input => input.Nrc.Trim()).ToArray();
        if (nrcs.Any(string.IsNullOrWhiteSpace))
            yield return "Enter an NRC for each referrer or remove unused rows.";
        if (nrcs.Count(nrc => nrc.Length > 0) < RequiredRefererCount)
            yield return $"Enter at least {RequiredRefererCount} referrer NRCs.";
        if (nrcs.Distinct(StringComparer.OrdinalIgnoreCase).Count() != nrcs.Length)
            yield return "Each referrer must have a different NRC.";
        if (nrcs.Any(nrc => nrc.Length > 0 && (!IsDifferentNrc(nrc, Holder1?.NrcNumber) ||
            (IsSharedAccount && !IsDifferentNrc(nrc, Holder2?.NrcNumber)))))
            yield return "An account holder cannot be a referrer.";

        decimal? balance = TryOptionalDecimal(OpeningBalance);
        if (!balance.HasValue)
            yield return "Enter a valid opening balance.";
        else if (SelectedCreateType is not null && balance < SelectedCreateType.MinimumOpeningBalance)
            yield return $"The minimum opening balance is {SelectedCreateType.MinimumOpeningBalance:N2}.";
        if (IsFixedDeposit && !PayoutAccounts.Any(account => account.Id == PayoutAccountId))
            yield return "Choose an eligible payout account.";
        if (!IsFixedDeposit) yield break;
        if (!RenewalInstructions.Contains(RenewalInstruction))
            yield return "Choose a renewal instruction.";
        if (SelectedInterestRateRule is not { } rule || !InterestRateRules.Contains(rule))
        {
            yield return "Choose an eligible interest rate rule.";
            yield break;
        }

        DateOnly today = DateOnly.FromDateTime(MyanmarTimeDisplay.ToMyanmarTime(DateTime.UtcNow));
        if (today < rule.EffectiveFrom || today > rule.EffectiveTo ||
            (rule.TermDays is > 0) == (rule.TermMonths is > 0))
            yield return "Choose an interest rate rule with a valid term for today's business date.";
        if (balance < rule.BalanceMin || balance > rule.BalanceMax)
            yield return "The opening balance falls outside the selected interest rate rule's balance range.";
    }

    private const int SigningRuleMaximumLength = 100;

    // Rebuilds the file inputs whenever the selected product changes so uploads always match its requirements.
    private void LoadRequiredDocumentInputs(long? accountTypeId)
    {
        RequiredDocumentInputs.Clear();
        if (!accountTypeId.HasValue)
        {
            return;
        }

        foreach (var requirement in RequiredDocuments
                     .Where(item => item.AccountTypeId == accountTypeId.Value)
                     .OrderBy(item => item.DocumentType, StringComparer.OrdinalIgnoreCase))
        {
            var source = _openingOptions?.ReusableDocuments?.FirstOrDefault(document =>
                string.Equals(document.DocumentType, requirement.DocumentType, StringComparison.OrdinalIgnoreCase));
            var input = new AccountDocumentInputViewModel(requirement.DocumentType, source);
            input.PropertyChanged += (_, _) => ContinueCreateStepCommand.RaiseCanExecuteChanged();
            RequiredDocumentInputs.Add(input);
        }
        ContinueCreateStepCommand.RaiseCanExecuteChanged();
    }

    // Discards document decisions whenever the account's customer identities change.
    private void InvalidateOpeningDocuments()
    {
        OpeningErrors.Clear();
        _holderRevision++;
        _openingOptions = null;
        RequiredDocumentInputs.Clear();
        RequiredDocuments.Clear();
        EligibleAccountTypes.Clear();
        SelectedCreateType = null;
        PayoutAccounts.Clear();
        PayoutAccountId = null;
        MaxCreateStepReached = Math.Min(MaxCreateStepReached, 2);
        if (CreateStep > 2) CreateStep = 2;
    }

    // Refreshes availability without letting a delayed response restore documents for previous holders.
    private async Task<bool> RefreshOpeningDocumentsAsync()
    {
        var revision = _holderRevision;
        var options = await _accountService.GetAccountOpeningOptionsAsync(HolderNrc1,
            IsSharedAccount ? HolderNrc2 : null, CancellationToken.None);
        if (revision != _holderRevision) return false;
        var selectedTypeId = SelectedCreateType?.Id;
        var localFiles = RequiredDocumentInputs.Where(input => input.NeedsFileUpload && input.IsSatisfied)
            .ToDictionary(input => input.DocumentType, input => input.FilePath!);
        _openingOptions = options;
        ReplaceItems(EligibleAccountTypes, options.AccountTypes);
        ReplaceItems(RequiredDocuments, options.RequiredDocuments);
        ReplaceItems(PayoutAccounts, options.PayoutAccounts);
        if (selectedTypeId.HasValue)
            SelectedCreateType = EligibleAccountTypes.FirstOrDefault(type => type.Id == selectedTypeId);
        LoadRequiredDocumentInputs(SelectedCreateType?.Id);
        foreach (var input in RequiredDocumentInputs.Where(input => input.NeedsFileUpload))
            if (localFiles.TryGetValue(input.DocumentType, out var path)) input.SetFilePath(path);
        return true;
    }

    // Adds rows up to the selected holders' required minimum without discarding entered extra rows.
    private void UpdateRequiredRefererInputs()
    {
        OnPropertyChanged(nameof(RequiredRefererCount));
        while (RefererInputs.Count < RequiredRefererCount)
            RefererInputs.Add(new AccountRefererInputViewModel());
    }

    private int CountRequiredReferers(CustomerLookupResponse? customer)
    {
        if (customer is null || SelectedCreateType is null) return 0;
        return customer.CustomerType switch
        {
            CustomerType.Citizen => SelectedCreateType.CitizenRequiredRefer,
            CustomerType.Foreigner => SelectedCreateType.ForeignRequiredRefer,
            _ => 0
        };
    }

    private void RemoveRefererInput(object? parameter)
    {
        if (parameter is AccountRefererInputViewModel input && RefererInputs.Count > RequiredRefererCount)
            RefererInputs.Remove(input);
    }

    private async Task<CustomerLookupResponse> LookupCustomerByIdentifierAsync(string identifier)
    {
        try
        {
            return await _accountService.GetCustomerByNrcAsync(identifier, CancellationToken.None);
        }
        catch (ApiException exception) when (exception.Code == MessageCode.CustomerNotFound)
        {
            // Only try passport lookup when the NRC lookup confirms there is no match.
            return await _accountService.GetCustomerByPassportNumberAsync(identifier, CancellationToken.None);
        }
    }

    private async Task LookupCustomersAsync()
    {
        ErrorMessage = string.Empty;
        InvalidateOpeningDocuments();
        Holder1 = null;
        Holder2 = null;
        if (string.IsNullOrWhiteSpace(HolderNrc1) || (IsSharedAccount && string.IsNullOrWhiteSpace(HolderNrc2)))
        {
            ShowError("Enter an NRC or passport number for each account holder.");
            return;
        }
        var missingCustomerNrcs = new List<string>();
        var revision = _holderRevision;
        var firstIdentifier = HolderNrc1;
        var secondIdentifier = HolderNrc2;
        var shared = IsSharedAccount;
        await RunBusyAsync(async () =>
        {
            try
            {
                var customer = await LookupCustomerByIdentifierAsync(firstIdentifier);
                if (revision != _holderRevision) return;
                Holder1 = customer;
            }
            catch (ApiException exception) when (exception.Code == MessageCode.CustomerNotFound)
            {
                if (revision != _holderRevision) return;
                missingCustomerNrcs.Add(firstIdentifier.Trim());
            }

            if (shared)
            {
                try
                {
                    var customer = await LookupCustomerByIdentifierAsync(secondIdentifier);
                    if (revision != _holderRevision) return;
                    Holder2 = customer;
                }
                catch (ApiException exception) when (exception.Code == MessageCode.CustomerNotFound)
                {
                    if (revision != _holderRevision) return;
                    missingCustomerNrcs.Add(secondIdentifier.Trim());
                }
            }
            if (AreHoldersKycVerified() && (!shared || Holder1?.Id != Holder2?.Id))
                await RefreshOpeningDocumentsAsync();
        }, "Could not load the account holders or their opening options.");
        if (revision != _holderRevision) return;
        if (!string.IsNullOrEmpty(ErrorMessage)) return;
        if (missingCustomerNrcs.Count > 0)
        {
            ShowError($"Customer(s) not found: {string.Join(", ", missingCustomerNrcs)}. Register them in Customer Management, then look them up again.");
            return;
        }
        if (!AreHoldersKycVerified())
        {
            ShowError("Each account holder must have verified KYC. Use Customer Management to complete KYC, then look them up again.");
        }
    }

    private bool AreHoldersKycVerified() =>
        Holder1?.KycStatus == KycStatus.Verified &&
        (!IsSharedAccount || Holder2?.KycStatus == KycStatus.Verified);

    private async Task OpenStatusDialogAsync(object? parameter)
    {
        if (parameter is not AccountSummaryResponse summary) return;
        await RunBusyAsync(async () =>
        {
            SelectedAccount = await _accountService.GetAccountAsync(summary.Id, CancellationToken.None);
            StatusToApply = StatusChangeOptions.FirstOrDefault();
            StatusReason = string.Empty;
            ShowStatusDialog = true;
        }, "Could not load the account for a status change.");
    }

    // Keeps list actions aligned with the status transitions supported by the server.
    private bool IsStatusActionAvailable(object? parameter)
    {
        return parameter is AccountSummaryResponse summary && summary.Status is "Active" or "Dormant" or "Suspended" or "Frozen";
    }

    private async Task ApplyStatusAsync()
    {
        if (SelectedAccount is null || string.IsNullOrWhiteSpace(StatusToApply)) return;
        await RunBusyAsync(async () =>
        {
            var updated = await _accountService.UpdateAccountStatusAsync(SelectedAccount.Id, StatusToApply, NullIfBlank(StatusReason), SelectedAccount.Version, CancellationToken.None);
            var row = Accounts.FirstOrDefault(item => item.Id == updated.Id);
            if (row is not null) { var index = Accounts.IndexOf(row); Accounts[index] = row with { Status = updated.Status }; }
            SelectedAccount = updated;
            ShowStatusDialog = false;
            InfoMessage = "Account status updated.";
        }, "Could not update the account status.");
    }

    // Suspends the chosen account from the list after the user confirms, since it stops all activity on it.
    private async Task SuspendAccountAsync(object? parameter)
    {
        if (parameter is not AccountSummaryResponse summary) return;

        var confirmed = _dialogService.Confirm(new ConfirmDialogOptions(
            Title: $"Suspend account {summary.AccountNo}?",
            Message: "The account will be suspended and cannot be used until its status is changed back to Active.",
            ConfirmText: "Suspend account",
            IsDestructive: true,
            IconKey: "Icon.Lock"));
        if (!confirmed) return;

        await RunBusyAsync(async () =>
        {
            var current = await _accountService.GetAccountAsync(summary.Id, CancellationToken.None);
            var updated = await _accountService.UpdateAccountStatusAsync(summary.Id, "Suspended", "Suspended from account list.", current.Version, CancellationToken.None);
            var row = Accounts.FirstOrDefault(item => item.Id == updated.Id);
            if (row is not null) { var index = Accounts.IndexOf(row); Accounts[index] = row with { Status = updated.Status }; }
            InfoMessage = "Account suspended.";
        }, "Could not suspend the account.");
    }

    private async Task LoadDetailCollectionsAsync(long accountId)
    {
        await Task.WhenAll(
            LoadDetailSectionAsync("transactions", () => _accountService.GetAccountTransactionsAsync(accountId, CancellationToken.None), AccountTransactions,
                value => IsLoadingTransactions = value, value => TransactionsErrorMessage = value, nameof(TransactionsSectionMessage)),
            LoadDetailSectionAsync("status history", () => _accountService.GetAccountStatusHistoryAsync(accountId, CancellationToken.None), AccountStatusHistory,
                value => IsLoadingStatusHistory = value, value => StatusHistoryErrorMessage = value, nameof(StatusHistorySectionMessage)),
            LoadDetailSectionAsync("interest accruals", () => _accountService.GetAccountInterestAccrualsAsync(accountId, CancellationToken.None), InterestAccruals,
                value => IsLoadingInterestAccruals = value, value => InterestAccrualsErrorMessage = value, nameof(InterestAccrualsSectionMessage)));
    }

    private async Task LoadDetailSectionAsync<T>(
        string sectionName,
        Func<Task<IReadOnlyList<T>>> load,
        ObservableCollection<T> target,
        Action<bool> setLoading,
        Action<string?> setError,
        string messageProperty)
    {
        setLoading(true);
        setError(null);
        target.Clear();
        OnPropertyChanged(messageProperty);
        try
        {
            var items = await load();
            ReplaceItems(target, items);
        }
        catch (Exception exception)
        {
            AppLog.WriteError($"{nameof(AccountManagementViewModel)}: Could not load account {sectionName}.", exception);
            setError(exception is AppException
                ? exception.Message
                : $"{sectionName} could not be loaded. You can still view the account details and try again later.");
        }
        finally
        {
            setLoading(false);
            OnPropertyChanged(messageProperty);
            OnPropertyChanged(sectionName switch
            {
                "transactions" => nameof(ShowTransactionsSectionMessage),
                "status history" => nameof(ShowStatusHistorySectionMessage),
                _ => nameof(ShowInterestAccrualsSectionMessage)
            });
        }
    }

    private void ClearDetailCollections()
    {
        AccountTransactions.Clear();
        AccountStatusHistory.Clear();
        InterestAccruals.Clear();
        TransactionsErrorMessage = null;
        StatusHistoryErrorMessage = null;
        InterestAccrualsErrorMessage = null;
        OnPropertyChanged(nameof(TransactionsSectionMessage));
        OnPropertyChanged(nameof(StatusHistorySectionMessage));
        OnPropertyChanged(nameof(InterestAccrualsSectionMessage));
        OnPropertyChanged(nameof(ShowTransactionsSectionMessage));
        OnPropertyChanged(nameof(ShowStatusHistorySectionMessage));
        OnPropertyChanged(nameof(ShowInterestAccrualsSectionMessage));
    }

    private static void ReplaceItems<T>(ObservableCollection<T> target, IEnumerable<T>? values)
    {
        target.Clear();
        if (values is null)
        {
            return;
        }

        foreach (var item in values)
        {
            target.Add(item);
        }
    }

    private async Task LoadInterestRateRulesAsync(long? accountTypeId)
    {
        _interestRulesRequest?.Cancel();
        _interestRulesRequest?.Dispose();
        _interestRulesRequest = null;
        InterestRateRules.Clear();
        SelectedInterestRateRule = null;
        OnPropertyChanged(nameof(HasNoInterestRateRules));
        ErrorMessage = string.Empty;
        if (!accountTypeId.HasValue)
        {
            SetLoadingInterestRateRules(false);
            return;
        }

        var request = new CancellationTokenSource();
        _interestRulesRequest = request;
        SetLoadingInterestRateRules(true);
        try
        {
            var rules = await _accountService.GetInterestRateRulesAsync(accountTypeId.Value, request.Token);
            if (request.IsCancellationRequested || SelectedCreateType?.Id != accountTypeId.Value)
            {
                return;
            }
            foreach (var rule in rules)
            {
                InterestRateRules.Add(rule);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // A newer product selection replaced this request.
        }
        catch (Exception exception)
        {
            if (!request.IsCancellationRequested && SelectedCreateType?.Id == accountTypeId.Value)
            {
                var message = exception is AppException or IOException
                    ? exception.Message
                    : "Could not load interest rate rules for this account type.";
                ReportError("Load interest rate rules", exception, message);
            }
        }
        finally
        {
            if (ReferenceEquals(_interestRulesRequest, request))
            {
                _interestRulesRequest = null;
                SetLoadingInterestRateRules(false);
            }
            request.Dispose();
            OnPropertyChanged(nameof(HasNoInterestRateRules));
        }
    }

    private void SetLoadingInterestRateRules(bool value)
    {
        if (IsLoadingInterestRateRules == value)
        {
            return;
        }
        IsLoadingInterestRateRules = value;
        OnPropertyChanged(nameof(IsLoadingInterestRateRules));
        OnPropertyChanged(nameof(HasNoInterestRateRules));
    }

    // Reports user-safe errors while retaining exception details in the debugger output.
    private void ReportError(string operation, Exception exception, string userMessage)
    {
        LogException(operation, exception);
        ShowError(string.IsNullOrWhiteSpace(userMessage)
            ? "The account operation could not be completed. Please try again."
            : userMessage);
    }

    // Recoverable account errors stay inline so users can correct the input or retry in place.
    private void ShowError(string message)
    {
        ErrorMessage = message;
    }

    private void LogException(string operation, Exception exception)
    {
        LogError($"{operation} failed.", exception);
    }

    private void NotifyScreenChanged()
    {
        OnPropertyChanged(nameof(IsListScreen));
        OnPropertyChanged(nameof(IsCreateScreen));
        OnPropertyChanged(nameof(IsDetailScreen));
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static decimal? TryOptionalDecimal(string value) => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var result) ? result : null;
}
