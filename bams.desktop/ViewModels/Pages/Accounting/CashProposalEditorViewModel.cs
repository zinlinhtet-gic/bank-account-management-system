using System.Collections.ObjectModel;
using System.IO;
using bams.desktop.Commands;
using bams.desktop.Constants;
using bams.desktop.DTOs.Accounting;
using bams.desktop.Services;
using bams.desktop.Utils;

namespace bams.desktop.ViewModels.Pages.Accounting;

/// <summary>Three-step investigator form. The server calculates and validates every posting effect.</summary>
public sealed class CashProposalEditorViewModel:ReconciliationOperationViewModel
{
    private readonly UnifiedReconciliationClient _unified;
    private readonly IAccountManagementService _accounts;
    private CashSourceOption? _accountDetails;
    private string _detailMessage = "";
    private CancellationTokenSource? _detailRequest;
    public CashSourceOption? AccountDetails { get => _accountDetails; private set => SetProperty(ref _accountDetails, value); }
    public string DetailMessage { get => _detailMessage; private set => SetProperty(ref _detailMessage, value); }
    private CashDiscrepancyDefinition? _kind;
    private int _step=1;
    private string _findings="",_evidence="",_amount="",_transaction="",_movement="",_destination="",_counterpart="",_handoff="",_payee="",_purpose="",_missingReceipt="";
    private string? _receiptName,_receiptType,_receiptBase64;
    private CashCorrectionPreview? _preview;
    private CashCorrectionInputs? _previewInputs;
    private CashSourceCatalog? _catalog;
    private string _sourceSearch = "";
    private CashSourceOption? _selectedAccount, _selectedTransaction, _selectedMovement, _selectedDestination, _selectedCounterpart, _selectedHandoff;
    public string SourceSearch { get => _sourceSearch; set => SetProperty(ref _sourceSearch, value); }
    public AsyncRelayCommand SearchSourcesCommand { get; }
    private IReadOnlyList<CashSourceOption>? _accountMatches;
    private CancellationTokenSource? _accountLookup;
    private string _accountQuery = "";
    private bool _validateAccountFields;
    private string _suggestedAmount = "";
    private bool ShowAccountErrors => NeedsAccount && _validateAccountFields;
    public string AccountError => ShowAccountErrors && SelectedAccount is null ? "Select a customer account." : "";
    public string AmountError => ShowAccountErrors && (!MoneyText.TryParse(Amount, out decimal amount) || amount <= 0)
        ? "Enter a positive amount." : "";
    public string FindingsError => ShowAccountErrors && string.IsNullOrWhiteSpace(Findings) ? "Enter investigation findings." : "";
    public string EvidenceError => ShowAccountErrors && string.IsNullOrWhiteSpace(Evidence) ? "Enter an evidence reference." : "";
    private string _lookupMessage = "";
    public IReadOnlyList<CashSourceOption>? AccountMatches { get => _accountMatches; private set => SetProperty(ref _accountMatches, value); }
    public string LookupMessage { get => _lookupMessage; private set => SetProperty(ref _lookupMessage, value); }
    public string AccountQuery
    {
        get => _accountQuery;
        set
        {
            if (!SetProperty(ref _accountQuery, value)) return;
            _accountLookup?.Cancel();
            AccountMatches = null;
            LookupMessage = "";
            if (!string.IsNullOrWhiteSpace(value) && ExceptionId is long exceptionId)
                _ = SearchAccountsAsync(exceptionId, value.Trim());
        }
    }
    public bool HasAccount => SelectedAccount is not null;
    private async Task SearchAccountsAsync(long exceptionId, string term)
    {
        using var request = new CancellationTokenSource();
        _accountLookup = request;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), request.Token);
            var results = await _unified.SourcesAsync(exceptionId, term, request.Token, accountNumbersOnly: true);
            if (!request.IsCancellationRequested) AccountMatches = results.Accounts;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested) LookupMessage = error.Message;
        }
        finally
        {
            if (_accountLookup == request) _accountLookup = null;
        }
    }
    public IReadOnlyList<CashSourceOption> TransactionOptions => _catalog?.Transactions ?? [];
    public IReadOnlyList<CashSourceOption> DestinationOptions => _catalog?.Sessions.Where(x => x.Id != _catalog.SourceSessionId).ToList() ?? [];
    public IReadOnlyList<CashSourceOption> MovementOptions => _catalog?.Movements.Where(x => x.SessionId == _catalog.SourceSessionId &&
        (SelectedKind?.Kind switch
        {
            CashDiscrepancyKind.IncorrectMovementAmount or CashDiscrepancyKind.WrongCashPosition => x.TransactionId.HasValue,
            CashDiscrepancyKind.TransferMismatch => x.Type is "TransferIn" or "TransferOut" or "VaultIssue" or "CashReceipt",
            CashDiscrepancyKind.HandoffMismatch => x.Type is "VaultReturnIn" or "VaultReturnOut",
            _ => true
        })).ToList() ?? [];
    public IReadOnlyList<CashSourceOption> CounterpartOptions => _catalog?.Movements.Where(x => x.Id != SelectedMovement?.Id &&
        x.SessionId == (SelectedKind?.Kind == CashDiscrepancyKind.DuplicateMovement ? _catalog.SourceSessionId : SelectedDestination?.Id)).ToList() ?? [];
    public IReadOnlyList<CashSourceOption> HandoffOptions => _catalog?.Handoffs.Where(x => x.SessionId == _catalog.SourceSessionId || x.DestinationSessionId == _catalog.SourceSessionId).ToList() ?? [];
    public IReadOnlyList<CashSourceJournalLine> SelectedJournalLines => _catalog?.JournalLines.Where(x => x.TransactionId == (SelectedTransaction?.Id ?? SelectedMovement?.TransactionId)).ToList() ?? [];
    public CashSourceOption? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (!SetProperty(ref _selectedAccount, value)) return;
            _detailRequest?.Cancel();
            AccountDetails = value;
            DetailMessage = "";
            Invalidate();
            OnPropertyChanged(nameof(HasAccount));
            if (value is not null && (string.IsNullOrWhiteSpace(value.AccountHolders) ||
                string.IsNullOrWhiteSpace(value.AccountType) || value.Amount is null || value.AvailableBalance is null))
                _ = LoadAccountDetailsAsync(value);
        }
    }

    private async Task LoadAccountDetailsAsync(CashSourceOption selected)
    {
        using var request = new CancellationTokenSource();
        _detailRequest = request;
        DetailMessage = "Loading account details?";
        try
        {
            var detail = await _accounts.GetAccountAsync(selected.Id, request.Token);
            if (request.IsCancellationRequested || detail.Id != selected.Id) return;
            AccountDetails = selected with
            {
                Label = detail.AccountNo, AccountType = detail.AccountTypeCode,
                Amount = detail.LedgerBalance, AvailableBalance = detail.AvailableBalance,
                AccountHolders = detail.Customers.Count == 0 ? "No holder recorded" :
                    string.Join(", ", detail.Customers.OrderByDescending(holder => holder.IsPrimary)
                        .Select(holder => $"{holder.FullName} ({holder.CustomerNo})"))
            };
            DetailMessage = "";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested) DetailMessage = $"Could not load account details. {error.Message}";
        }
        finally
        {
            if (_detailRequest == request) _detailRequest = null;
        }
    }
    public CashSourceOption? SelectedTransaction { get => _selectedTransaction; set { if (SetProperty(ref _selectedTransaction, value)) { TransactionId = value?.Id.ToString() ?? ""; OnPropertyChanged(nameof(SelectedJournalLines)); } } }
    public CashSourceOption? SelectedMovement { get => _selectedMovement; set { if (SetProperty(ref _selectedMovement, value)) { MovementId = value?.Id.ToString() ?? ""; SelectedCounterpart = null; OnPropertyChanged(nameof(CounterpartOptions)); OnPropertyChanged(nameof(SelectedJournalLines)); if (value?.Amount is decimal amount && SelectedKind?.Kind is CashDiscrepancyKind.IncorrectMovementAmount or CashDiscrepancyKind.TransferMismatch or CashDiscrepancyKind.HandoffMismatch) Amount = amount.ToString("0.00"); } } }
    public CashSourceOption? SelectedDestination { get => _selectedDestination; set { if (SetProperty(ref _selectedDestination, value)) { DestinationId = value?.Id.ToString() ?? ""; SelectedCounterpart = null; OnPropertyChanged(nameof(CounterpartOptions)); } } }
    public CashSourceOption? SelectedCounterpart { get => _selectedCounterpart; set { if (SetProperty(ref _selectedCounterpart, value)) CounterpartMovementId = value?.Id.ToString() ?? ""; } }
    public CashSourceOption? SelectedHandoff { get => _selectedHandoff; set { if (SetProperty(ref _selectedHandoff, value)) HandoffId = value?.Id.ToString() ?? ""; } }
    private async Task LoadSourcesAsync(CancellationToken ct)
    {
        if (!ExceptionId.HasValue) return;
        Invalidate();
        CashSourceOption? transaction = SelectedTransaction, movement = SelectedMovement,
            destination = SelectedDestination, counterpart = SelectedCounterpart, handoff = SelectedHandoff;
        CashSourceCatalog loaded = await _unified.SourcesAsync(ExceptionId.Value, SourceSearch, ct);
        IReadOnlyList<CashSourceJournalLine> retainedJournal = _catalog?.JournalLines.Where(line =>
            !loaded.JournalLines.Any(current => current.TransactionId == line.TransactionId) &&
            (line.TransactionId == transaction?.Id || line.TransactionId == movement?.TransactionId)).ToList() ?? [];
        _catalog = loaded with
        {
            Transactions = KeepSelected(loaded.Transactions, transaction),
            Movements = KeepSelected(loaded.Movements, movement, counterpart), Sessions = KeepSelected(loaded.Sessions, destination),
            Handoffs = KeepSelected(loaded.Handoffs, handoff), JournalLines = loaded.JournalLines.Concat(retainedJournal).ToList()
        };
        SelectedTransaction = _catalog.Transactions.SingleOrDefault(x => x.Id == transaction?.Id);
        SelectedMovement = _catalog.Movements.SingleOrDefault(x => x.Id == movement?.Id);
        SelectedDestination = _catalog.Sessions.SingleOrDefault(x => x.Id == destination?.Id);
        SelectedCounterpart = _catalog.Movements.SingleOrDefault(x => x.Id == counterpart?.Id);
        SelectedHandoff = _catalog.Handoffs.SingleOrDefault(x => x.Id == handoff?.Id);
        foreach (string name in new[] { nameof(TransactionOptions), nameof(MovementOptions), nameof(DestinationOptions), nameof(CounterpartOptions), nameof(HandoffOptions), nameof(SelectedJournalLines) }) OnPropertyChanged(name);
    }
    private static IReadOnlyList<CashSourceOption> KeepSelected(IReadOnlyList<CashSourceOption> values, params CashSourceOption?[] selected) =>
        values.Concat(selected.OfType<CashSourceOption>()).DistinctBy(value => value.Id).ToList();
    public ObservableCollection<CashDiscrepancyDefinition> Kinds { get; }=[];
    // Only these discrepancy kinds are offered in the picker; other kinds stay defined server-side but hidden here.
    private static readonly CashDiscrepancyKind[] VisibleCashDiscrepancyKinds =
        [CashDiscrepancyKind.CountEntryError, CashDiscrepancyKind.BankExpenseNotRecorded , CashDiscrepancyKind.UnrecordedDeposit,CashDiscrepancyKind.UnrecordedWithdrawal];
    public CashDiscrepancyDefinition? SelectedKind { get=>_kind; set { if(SetProperty(ref _kind,value)) { _validateAccountFields = false; if(value?.Kind==CashDiscrepancyKind.CountEntryError) Amount=""; else if (NeedsAccount && string.IsNullOrWhiteSpace(Amount)) Amount = _suggestedAmount; Invalidate(); foreach(string name in new[]{nameof(NeedsAccount),nameof(NeedsTransaction),nameof(NeedsMovement),nameof(NeedsDestination),nameof(NeedsExpense),nameof(NeedsCounterpart),nameof(NeedsHandoff),nameof(NeedsAmount),nameof(AmountLabel),nameof(KindDescription),nameof(CounterpartOptions),nameof(NeedsSources),nameof(MovementOptions)}) OnPropertyChanged(name); } } }
    public int Step { get=>_step; private set { SetProperty(ref _step,value); OnPropertyChanged(nameof(IsStep1)); OnPropertyChanged(nameof(IsStep2)); OnPropertyChanged(nameof(IsStep3)); } }
    public bool IsStep1=>Step==1; public bool IsStep2=>Step==2; public bool IsStep3=>Step==3;
    public bool NeedsSources => NeedsTransaction || NeedsMovement || NeedsDestination || NeedsHandoff;
    public bool NeedsAmount=>SelectedKind?.Kind is CashDiscrepancyKind.CountEntryError or CashDiscrepancyKind.UnrecordedDeposit or CashDiscrepancyKind.UnrecordedWithdrawal or CashDiscrepancyKind.IncorrectMovementAmount or CashDiscrepancyKind.TransferMismatch or CashDiscrepancyKind.HandoffMismatch or CashDiscrepancyKind.UnexplainedOverShort or CashDiscrepancyKind.BankExpenseNotRecorded;
    public string KindDescription => SelectedKind?.Kind switch
    {
        CashDiscrepancyKind.UnrecordedDeposit => "Cash was received but the deposit was never posted.",
        CashDiscrepancyKind.UnrecordedWithdrawal => "Cash was paid out but the withdrawal was never posted.",
        _ => ""
    };
    public string AmountLabel=>SelectedKind?.Kind switch
    {
        CashDiscrepancyKind.UnrecordedDeposit=>"Deposit amount",
        CashDiscrepancyKind.UnrecordedWithdrawal=>"Withdrawal amount",
        CashDiscrepancyKind.CountEntryError=>"Actual counted cash",
        CashDiscrepancyKind.IncorrectMovementAmount or CashDiscrepancyKind.TransferMismatch or CashDiscrepancyKind.HandoffMismatch=>"Correct movement total (not adjustment amount)",
        _=>"Amount"
    };
    public bool NeedsAccount=>SelectedKind?.Kind is CashDiscrepancyKind.UnrecordedDeposit or CashDiscrepancyKind.UnrecordedWithdrawal;
    public bool NeedsTransaction=>SelectedKind?.Kind==CashDiscrepancyKind.MissingMovement;
    public bool NeedsMovement=>SelectedKind?.Kind is CashDiscrepancyKind.DuplicateMovement or CashDiscrepancyKind.IncorrectMovementAmount or CashDiscrepancyKind.WrongCashPosition or CashDiscrepancyKind.TransferMismatch or CashDiscrepancyKind.HandoffMismatch;
    public bool NeedsDestination=>SelectedKind?.Kind is CashDiscrepancyKind.WrongCashPosition or CashDiscrepancyKind.TransferMismatch or CashDiscrepancyKind.HandoffMismatch;
    public bool NeedsCounterpart=>SelectedKind?.Kind is CashDiscrepancyKind.DuplicateMovement or CashDiscrepancyKind.TransferMismatch or CashDiscrepancyKind.HandoffMismatch;
    public bool NeedsHandoff=>SelectedKind?.Kind==CashDiscrepancyKind.HandoffMismatch;
    public bool NeedsExpense=>SelectedKind?.Kind==CashDiscrepancyKind.BankExpenseNotRecorded;
    public string Findings { get=>_findings; set { SetProperty(ref _findings,value); Invalidate(); } }
    public string Evidence { get=>_evidence; set { SetProperty(ref _evidence,value); Invalidate(); } }
    public string Amount { get=>_amount; set { SetProperty(ref _amount,value); Invalidate(); } }
    public string TransactionId { get=>_transaction; set { SetProperty(ref _transaction,value); Invalidate(); } }
    public string MovementId { get=>_movement; set { SetProperty(ref _movement,value); Invalidate(); } }
    public string DestinationId { get=>_destination; set { SetProperty(ref _destination,value); Invalidate(); } }
    public string CounterpartMovementId { get=>_counterpart; set { SetProperty(ref _counterpart,value); Invalidate(); } }
    public string HandoffId { get=>_handoff; set { SetProperty(ref _handoff,value); Invalidate(); } }
    public string Payee { get=>_payee; set { SetProperty(ref _payee,value); Invalidate(); } }
    public string Purpose { get=>_purpose; set { SetProperty(ref _purpose,value); Invalidate(); } }
    public string MissingReceiptReason { get=>_missingReceipt; set { SetProperty(ref _missingReceipt,value); Invalidate(); } }
    public string? ReceiptName=>_receiptName;
    public CashCorrectionPreview? Preview
    {
        get => _preview;
        private set { if (SetProperty(ref _preview, value)) OnPropertyChanged(nameof(PositionPreviewRows)); }
    }

    // Keeps the projected physical balance and its unresolved difference distinct from the entered recount total.
    public sealed record PositionPreviewRow(CashPositionCorrectionEffect Effect)
    {
        public decimal? RemainingDifference => Effect.AfterCounted - Effect.AfterExpected;
    }

    public IReadOnlyList<PositionPreviewRow> PositionPreviewRows =>
        Preview?.PositionEffects.Select(effect => new PositionPreviewRow(effect)).ToList() ?? [];
    public RelayCommand PreviousCommand { get; }
    public AsyncRelayCommand ContinueCommand { get; }
    public AsyncRelayCommand SubmitCommand { get; }
    public AsyncRelayCommand AttachCommand { get; }
    public CashProposalEditorViewModel(ReconciliationWorkflowClient c,IReconciliationService e,AuthContext a,
        UnifiedReconciliationClient unified,IDialogService dialogs,IAccountManagementService accounts):base(c,e,a)
    {
        _unified=unified;
        _accounts = accounts;
        SearchSourcesCommand = new(() => RunAsync(() => LoadSourcesAsync(default)));
        PreviousCommand=new(_=> { if(Step>1) Step--; });
        ContinueCommand=new(()=>RunAsync(async()=>
        {
            if(SelectedKind==null) { ErrorMessage="Choose a discrepancy."; return; }
            if(Step==1) { if (NeedsSources) await LoadSourcesAsync(default); Step=2; return; }
            CashCorrectionInputs? input=GetInputs();
            if(input==null || ExceptionId==null) return;
            Preview=await unified.PreviewAsync(ExceptionId.Value,input);
            _previewInputs=input; Step=3;
        }));
        SubmitCommand=new(()=>RunAsync(async()=>
        {
            if(ExceptionId==null || Preview==null || _previewInputs==null) return;
            await unified.SubmitAsync(ExceptionId.Value,_previewInputs,Preview.PreviewHash);
            Navigate(PageNames.AssignedReconciliationTasks);
        }));
        AttachCommand=new(()=>RunAsync(async()=>
        {
            string? path=dialogs.PickFile("Expense receipt","Receipts|*.pdf;*.jpg;*.jpeg;*.png");
            if(path==null) return;
            try
            {
                FileInfo info=new(path);
                if(info.Length>5*1024*1024) { ErrorMessage="Receipt must be no larger than 5 MB."; return; }
                byte[] data=await File.ReadAllBytesAsync(path);
                _receiptBase64=Convert.ToBase64String(data); _receiptName=Path.GetFileName(path);
                _receiptType=Path.GetExtension(path).ToLowerInvariant() switch { ".pdf"=>"application/pdf", ".png"=>"image/png", _=>"image/jpeg" };
                OnPropertyChanged(nameof(ReceiptName)); Invalidate();
            }
            catch(IOException error) { ErrorMessage=error.Message; }
            catch(UnauthorizedAccessException error) { ErrorMessage=error.Message; }
        }));
    }
    private void Invalidate()
    {
        Preview = null;
        _previewInputs = null;
        OnPropertyChanged(nameof(AccountError));
        OnPropertyChanged(nameof(AmountError));
        OnPropertyChanged(nameof(FindingsError));
        OnPropertyChanged(nameof(EvidenceError));
    }
    private CashCorrectionInputs? GetInputs()
    {
        if (NeedsAccount)
        {
            _validateAccountFields = true;
            Invalidate();
            if (AccountError != "" || AmountError != "" || FindingsError != "" || EvidenceError != "") return null;
        }
        decimal? amount=null;
        if(NeedsAmount && !string.IsNullOrWhiteSpace(Amount)) { if(!MoneyText.TryParse(Amount,out decimal parsed)) { ErrorMessage="Enter a valid amount."; return null; } amount=parsed; }
        if((NeedsTransaction && !long.TryParse(TransactionId,out _)) ||
            (NeedsMovement && !long.TryParse(MovementId,out _)) || (NeedsDestination && !long.TryParse(DestinationId,out _)) ||
            (NeedsCounterpart && !long.TryParse(CounterpartMovementId,out _)) || (NeedsHandoff && !long.TryParse(HandoffId,out _)))
        { ErrorMessage="Enter valid source identifiers for the selected discrepancy."; return null; }
        return new(SelectedKind!.Kind,Findings,Evidence,amount,NeedsAccount?SelectedAccount?.Id:null,
            NeedsTransaction?long.Parse(TransactionId):null,NeedsMovement?long.Parse(MovementId):null,
            NeedsDestination?long.Parse(DestinationId):null,NeedsExpense?Payee:null,NeedsExpense?Purpose:null,
            NeedsExpense?_receiptName:null,NeedsExpense?_receiptType:null,NeedsExpense?_receiptBase64:null,NeedsExpense?MissingReceiptReason:null,NeedsCounterpart?long.Parse(CounterpartMovementId):null,NeedsHandoff?long.Parse(HandoffId):null);
    }
    public override Task InitializeAsync(CancellationToken ct=default)=>RunAsync(async()=>
    {
        Kinds.Clear();
        decimal physicalDifference = 0m;
        if(ExceptionId.HasValue)
        {
            ReconciliationExceptionDetailResponse detail=await Existing.GetExceptionByIdAsync(ExceptionId.Value,ct);
            _suggestedAmount = Math.Abs(detail.Exception.Difference).ToString("0.00");
            Amount = _suggestedAmount;
            if (detail.Exception.Type == "CashBalance")
                physicalDifference = detail.Exception.ActualAmount - detail.Exception.ExpectedAmount;
        }
        foreach (var definition in await _unified.DefinitionsAsync(ct))
        {
            if (!VisibleCashDiscrepancyKinds.Contains(definition.Kind)) continue;
            if (definition.Kind == CashDiscrepancyKind.UnrecordedDeposit && physicalDifference <= 0m) continue;
            if (definition.Kind == CashDiscrepancyKind.UnrecordedWithdrawal && physicalDifference >= 0m) continue;
            Kinds.Add(definition);
        }
    });
}
