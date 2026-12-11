using System.Collections.ObjectModel;
using System.IO;
using bams.desktop.Commands;
using bams.desktop.Constants;
using bams.desktop.DTOs.Accounting;
using bams.desktop.Exceptions;
using bams.desktop.Services;

namespace bams.desktop.ViewModels.Pages.Accounting;

public sealed class ReconciliationActionDialog : ViewModelBase, IDialogViewModel
{
    public event Action<bool>? CloseRequested;
    public bool CanCloseOnBackdropClick => false;
    public bool CanCancel => !ConfirmCommand.IsRunning;
    private string? _errorMessage;
    public string? ErrorMessage { get => _errorMessage; private set => SetProperty(ref _errorMessage, value); }
    public string Title { get; }
    public bool IsAssignment { get; }
    public IReadOnlyList<ReconciliationStaffOptionResponse> Staff { get; }
    private ReconciliationStaffOptionResponse? _selected;
    private string _note = "";
    public ReconciliationStaffOptionResponse? SelectedStaff { get => _selected; set => SetProperty(ref _selected,value); }
    public string Note { get => _note; set => SetProperty(ref _note,value); }
    public AsyncRelayCommand ConfirmCommand { get; }
    public RelayCommand CancelCommand { get; }
    public ReconciliationActionDialog(string title, bool assignment, IReadOnlyList<ReconciliationStaffOptionResponse>? staff = null,
        Func<long, string, Task>? assignAsync = null)
    {
        Title = title;
        IsAssignment = assignment;
        Staff = staff ?? [];
        ConfirmCommand = new(async () =>
        {
            if (Note.Trim().Length < 5 || (IsAssignment && SelectedStaff is null)) return;
            ErrorMessage = null;
            try
            {
                if (assignAsync is not null)
                    await assignAsync(SelectedStaff!.Id, Note);
                CloseRequested?.Invoke(true);
            }
            catch (AppException error)
            {
                ErrorMessage = error.Message;
            }
        });
        ConfirmCommand.CanExecuteChanged += (_, _) => OnPropertyChanged(nameof(CanCancel));
        CancelCommand = new(_ => CloseRequested?.Invoke(false), _ => CanCancel);
    }
}

/// <summary>The master queue and assigned-task page share row actions and the same server check.</summary>
public class UnifiedReconciliationViewModel : ReconciliationOperationViewModel
{
    private readonly UnifiedReconciliationClient _unified;
    private DateTime _from=DateTime.Today, _to=DateTime.Today;
    private bool _isAccountTabSelected = true;
    private bool _isCashTabSelected;
    private UnifiedExceptionRow? _selectedAccountException;
    private UnifiedExceptionRow? _selectedCashException;
    public virtual bool AssignedOnly => false;
    public UnifiedExceptionRow? SelectedAccountException { get=>_selectedAccountException; set=>SetProperty(ref _selectedAccountException,value); }
    public UnifiedExceptionRow? SelectedCashException { get=>_selectedCashException; set=>SetProperty(ref _selectedCashException,value); }
    public bool IsEmbedded { get; set; }
    public bool CanManage => !AssignedOnly && (Auth.HasPermission(PermissionCodes.Accounting) || CanApprove);
    public bool CanForcePass => !AssignedOnly && CanApprove;
    public DateTime FromDate { get=>_from; set=>SetProperty(ref _from,value); }
    public DateTime ToDate { get=>_to; set=>SetProperty(ref _to,value); }
    public bool IsAccountTabSelected { get=>_isAccountTabSelected; set { if(SetProperty(ref _isAccountTabSelected,value) && value) IsCashTabSelected=false; } }
    public bool IsCashTabSelected { get=>_isCashTabSelected; set { if(SetProperty(ref _isCashTabSelected,value) && value) IsAccountTabSelected=false; } }
    public ObservableCollection<UnifiedExceptionRow> AccountExceptions { get; }=[];
    public ObservableCollection<UnifiedExceptionRow> CashExceptions { get; }=[];
    public AsyncRelayCommand PollCommand { get; }
    public AsyncRelayCommand CheckCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand AssignCommand { get; }
    public AsyncRelayCommand ForcePassCommand { get; }
    public RelayCommand DetailCommand { get; }
    public RelayCommand PerformCommand { get; }
    public UnifiedReconciliationViewModel(ReconciliationWorkflowClient c,IReconciliationService e,AuthContext a,
        UnifiedReconciliationClient unified,IDialogService dialogs):base(c,e,a)
    {
        _unified=unified;
        DetailCommand=new(value=> { if(AssignedOnly && value is UnifiedExceptionRow row) Navigate(PageNames.TaskDetail,row.Id); });
        PollCommand = new(() => InitializeAsync(), () => !IsBusy);
        CheckCommand=new(()=>RunAsync(async()=>Apply(await unified.CheckAsync(DateOnly.FromDateTime(FromDate),DateOnly.FromDateTime(ToDate)))));
        RefreshCommand=new(()=>InitializeAsync());
        PerformCommand=new(value=> { if(value is UnifiedExceptionRow row && row.AssignedTo==Auth.UserId)
            Navigate(row.PositionSessionId.HasValue?PageNames.CashProposalEditor:PageNames.ReconciliationProposalEditor,row.Id); },
            value=> value is UnifiedExceptionRow row && row.AssignedTo==Auth.UserId && CanInvestigate);
        AssignCommand=new(value=>RunAsync(async()=>
        {
            if(value is not UnifiedExceptionRow row) return;
            IReadOnlyList<ReconciliationStaffOptionResponse> staff=await Existing.GetInvestigatorOptionsAsync(default);
            ReconciliationActionDialog dialog=new("Assign investigator", true, staff,
                (investigatorId, note) => unified.AssignAsync(row.Id, investigatorId, note));
            if (dialogs.ShowDialog(dialog)) await LoadAsync(default);
        }),_=>CanManage);
        ForcePassCommand=new(value=>RunAsync(async()=>
        {
            if(value is not UnifiedExceptionRow row) return;
            ReconciliationActionDialog dialog=new("Force pass exception",false);
            if(dialogs.ShowDialog(dialog)) { await unified.ForcePassAsync(row.Id,dialog.Note); await LoadAsync(default); }
        }),_=>CanForcePass);
    }
    private void Apply(UnifiedReconciliationResponse response)
    {
        // Polling replaces the rows; keep the selected exceptions, or select the one a notification points to.
        long? focusId=TakeFocusId();
        long? accountId=SelectedAccountException?.Id, cashId=SelectedCashException?.Id;
        AccountExceptions.Clear(); foreach(UnifiedExceptionRow row in response.AccountAndGl) AccountExceptions.Add(row);
        CashExceptions.Clear(); foreach(UnifiedExceptionRow row in response.Cash) CashExceptions.Add(row);
        SelectedAccountException=AccountExceptions.FirstOrDefault(row=>row.Id==(focusId ?? accountId));
        SelectedCashException=CashExceptions.FirstOrDefault(row=>row.Id==(focusId ?? cashId));
        if(focusId.HasValue && SelectedCashException is not null) IsCashTabSelected=true;
        else if(focusId.HasValue && SelectedAccountException is not null) IsAccountTabSelected=true;
    }
    private async Task LoadAsync(CancellationToken ct)
    {
        if(AssignedOnly)
        {
            IReadOnlyList<UnifiedExceptionRow> rows=await _unified.TasksAsync(ct);
            Apply(new(0,default,default,rows.Where(x=>!x.PositionSessionId.HasValue).ToList(),rows.Where(x=>x.PositionSessionId.HasValue).ToList()));
        }
        else Apply(await _unified.ReadAsync(DateOnly.FromDateTime(FromDate),DateOnly.FromDateTime(ToDate),ct));
    }
    public override Task InitializeAsync(CancellationToken ct=default)=>RunAsync(()=>LoadAsync(ct));
}

public sealed class AssignedReconciliationTasksViewModel(ReconciliationWorkflowClient c,IReconciliationService e,AuthContext a,
    UnifiedReconciliationClient u,IDialogService d):UnifiedReconciliationViewModel(c,e,a,u,d)
{ public override bool AssignedOnly=>true; }

public sealed record ReconcileProposalRow(long Id,long ExceptionId,string Category,string Discrepancy,string Findings,
    string Evidence,string Details,decimal? Amount,long ProposerId,bool IsCash,string? ReceiptName=null,string? ReceiptBase64=null);

public sealed class ReconcileProposalsViewModel:ReconciliationOperationViewModel
{
    private readonly UnifiedReconciliationClient _unified;
    private ReconcileProposalRow? _selectedProposal;
    public ObservableCollection<ReconcileProposalRow> Proposals { get; }=[];
    public ReconcileProposalRow? SelectedProposal { get=>_selectedProposal; set=>SetProperty(ref _selectedProposal,value); }
    public AsyncRelayCommand PollCommand { get; }
    public AsyncRelayCommand AcceptCommand { get; }
    public AsyncRelayCommand RejectCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand ReceiptCommand { get; }
    public ReconcileProposalsViewModel(ReconciliationWorkflowClient c,IReconciliationService e,AuthContext a,
        UnifiedReconciliationClient u,IDialogService dialogs):base(c,e,a)
    {
        _unified=u;
        PollCommand = new(() => InitializeAsync(), () => !IsBusy);
        AcceptCommand=new(value=>ReviewAsync(value,true,dialogs),_=>CanApprove);
        RejectCommand=new(value=>ReviewAsync(value,false,dialogs),_=>CanApprove);
        RefreshCommand=new(()=>InitializeAsync());
        ReceiptCommand=new(value=>RunAsync(async()=>
        {
            if(value is not ReconcileProposalRow {ReceiptName:not null,ReceiptBase64:not null} row) return;
            string? path=dialogs.PickSaveFile("Save expense receipt",row.ReceiptName,"Receipt|*.pdf;*.jpg;*.jpeg;*.png");
            if(path==null) return;
            await File.WriteAllBytesAsync(path,Convert.FromBase64String(row.ReceiptBase64));
        }),value=>value is ReconcileProposalRow {ReceiptName:not null,ReceiptBase64:not null});
    }
    private Task ReviewAsync(object? value,bool approve,IDialogService dialogs)=>RunAsync(async()=>
    {
        if(value is not ReconcileProposalRow row) return;
        ReconciliationReviewDialog dialog;
        if (row.IsCash)
        {
            CashProposalEvidence evidence = await _unified.CashEvidenceAsync(row.Id);
            CashCorrectionPreview? preview = evidence.Preview;
            dialog = new($"Review cash proposal #{row.Id} - {row.Discrepancy}", evidence.Proposal.Inputs.Findings,
                evidence.Proposal.Inputs.EvidenceReference, $"{preview?.Explanation}\nPosting date: {preview?.PostingDate:yyyy-MM-dd}\n{row.Details}", evidence.Warning,
                evidence.OriginalJournal.Select(line => new ReviewJournalRow(line.GlCode, line.Direction, line.Amount, $"Transaction #{line.TransactionId}")).ToList(),
                preview?.JournalLines.Select(line => new ReviewJournalRow(line.GlCode, line.Direction, line.Amount, $"Customer #{line.CustomerAccountId}")).ToList() ?? [],
                preview?.AccountEffects.SelectMany(effect => new ReviewBalanceRow[]
                {
                    new($"Ledger account #{effect.AccountId}", effect.Before, effect.Change, effect.After),
                    new($"Available account #{effect.AccountId}", effect.BeforeAvailable, effect.Change, effect.AfterAvailable)
                }).ToList() ?? [],
                preview?.PositionEffects ?? [], evidence.SourceUnchanged && evidence.Proposal.Status == ProposalStatus.PendingApproval);
        }
        else
        {
            CorrectionProposalResponse proposal = await Client.ProposalAsync(row.Id, default);
            CorrectionEvidence evidence = await Client.EvidenceAsync(proposal.Inputs.TransactionId, default);
            CorrectionPreview? preview = proposal.Preview;
            dialog = new($"Review account/GL proposal #{row.Id} - {row.Discrepancy}", proposal.Inputs.Findings,
                proposal.Inputs.EvidenceReference, $"{preview?.Explanation}\nPosting date: {preview?.PostingDate:yyyy-MM-dd}", null,
                evidence.JournalEntries.Select(line => new ReviewJournalRow($"GL #{line.GlAccountId}", line.EntryType.ToString(), line.Amount, $"{line.PostingDate:yyyy-MM-dd} / customer #{line.CustomerAccountId}")).ToList(),
                preview?.Lines.Select(line => new ReviewJournalRow($"{line.Ledger} #{line.AccountId}", line.Direction.ToString(), line.Amount, $"{line.PostingDate:yyyy-MM-dd} / customer #{line.CustomerAccountId}")).ToList() ?? [],
                preview?.Balances.Select(effect => new ReviewBalanceRow($"Account #{effect.AccountId}", effect.Before, effect.Change, effect.After)).ToList() ?? [],
                [], proposal.Status == ProposalStatus.PendingApproval && preview is not null);
        }
        if (!dialogs.ShowDialog(dialog)) return;
        if(row.IsCash) await _unified.ReviewAsync(row.Id,dialog.Approved,dialog.Note);
        else await Client.ReviewAsync(row.Id,new(dialog.Approved,dialog.Note),default);
        await LoadAsync(default);
    });
    private async Task LoadAsync(CancellationToken ct)
    {
        // Account and cash proposal ids overlap, so the selection is matched on both id and kind.
        bool focusIsCash=FocusIsCash;
        long? focusId=TakeFocusId();
        (long Id,bool IsCash)? selected=focusId.HasValue ? (focusId.Value,focusIsCash)
            : SelectedProposal is null ? null : (SelectedProposal.Id,SelectedProposal.IsCash);
        Proposals.Clear();
        foreach(CorrectionProposalResponse p in (await Client.ProposalsAsync(null,ct)).Where(x=>x.Status==ProposalStatus.PendingApproval))
            Proposals.Add(new(p.Id,p.ExceptionId,"Account / GL",p.Kind.ToString(),p.Inputs.Findings,p.Inputs.EvidenceReference,
                p.Preview is null ? "" : p.Preview.Explanation + $"\nPosting date: {p.Preview.PostingDate:yyyy-MM-dd}" + "\n" + string.Join("\n",p.Preview.Lines.Select(line=>$"{line.Direction} {line.Amount:N2} GL {line.AccountId} / customer {line.CustomerAccountId}")),
                p.Preview?.SuggestedAmount,p.ProposerId,false));
        foreach(CashCorrectionProposalResponse p in await _unified.PendingAsync(ct))
            Proposals.Add(new(p.Id,p.ExceptionId,"Cash",p.Kind.ToString(),p.Inputs.Findings,p.Inputs.EvidenceReference,
                $"Source date: {p.SourceBusinessDate:yyyy-MM-dd}; Posting date: {p.PostingDate:yyyy-MM-dd}; Account: {p.Inputs.AccountId}; Transaction: {p.Inputs.TransactionId}; Movement: {p.Inputs.MovementId}; Counterpart/retained: {p.Inputs.CounterpartMovementId}; Handoff: {p.Inputs.HandoffId}; Destination: {p.Inputs.DestinationSessionId}; Payee: {p.Inputs.Payee}; Purpose: {p.Inputs.Purpose}; Receipt: {p.Inputs.ReceiptFileName}; Missing receipt reason: {p.Inputs.MissingReceiptReason}",
                p.Inputs.Amount,p.ProposerId,true,p.Inputs.ReceiptFileName,p.Inputs.ReceiptBase64));
        SelectedProposal=selected is null ? null
            : Proposals.FirstOrDefault(row=>row.Id==selected.Value.Id && row.IsCash==selected.Value.IsCash);
    }
    public override Task InitializeAsync(CancellationToken ct=default)=>RunAsync(()=>LoadAsync(ct));
}
