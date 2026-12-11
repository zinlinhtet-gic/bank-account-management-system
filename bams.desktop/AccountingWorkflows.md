# Accounting and End-of-Day Workflows

The Accounting navigation contains General Ledger, Journal Entries, End of Day, and Bank Expense Recording. Reconciliation has its own navigation group; Cash Management retains teller cash-session operations. Pages use the existing MVVM flow: views bind to page ViewModels, ViewModels call typed client services, and services use the shared `ApiClient`.

## Journal tables

The GL account detail and Accounting Entries pages use the shared `AccountingJournalTable`. Each transaction is shown as one block. Its header gives the transaction number, type, date and time (and the posting date when it differs), description, Dr/Cr totals and a Balanced/Unbalanced badge. Below the header are its journal lines, debits first, each with a Dr/Cr badge, GL code and name, Account No, Account Owner, and the debit or credit amount.

Account Owner is the account's primary holder (`customerAccountOwnerName` in `AccountingEntryResponse`). Bank-level GL lines with no customer account, such as Cash on Hand, fee income or interest payable, show a "Bank internal" badge and "Bank" as the owner.

On GL account detail, lines that post to the viewed account are highlighted. On Accounting Entries, filters (dates, GL account, entry type) choose which transactions appear, but the server always returns every line of each transaction, so blocks stay complete and balanced. The lines that matched the filter are highlighted.

## Accounting Entries pages and Excel export

The Accounting sidebar group has three entries pages. Each is its own nav item and loads its data when opened.

- **Accounting Entries**: all entries, filters empty by default.
- **Current Month Entries**: the same view and API as Accounting Entries (`AccountingEntriesViewModel` created by `NavigationService` in current-month mode). Dates default to the first and last day of the current Myanmar business month; a month with no postings shows the empty state. Reset restores the current month.
- **Monthly Summaries**: `GET /api/accounting/monthly-summaries` called with no filters (year, month and glAccountId are optional on the server). Rows are grouped per month (month, GL account count, total debit, total credit). Clicking a row opens the Accounting Entries page filtered to that month (`MainViewModel.OpenAccountingEntriesForMonth` and `AccountingEntriesViewModel.LoadMonthAsync`), GL account set to all.

**Export to Excel** (button in the table title row, right of the transaction count) opens `ExportAccountingDialogViewModel`: account type ("All Account" or a GL account class), start and end month/year, and a save location chosen with the Save dialog. Validation uses `RequiredFieldMissing` (no location) and `InvalidDateRange` (start after end).

The backend does not save the file to a chosen folder: the client downloads it to a temp file and `AccountingExportService` moves it to the chosen path, then deletes the temp file. **The server export route does not exist yet.** `ApiConstants.AccountingExportEndpoint` and `DownloadExportToTemporaryFileAsync` are placeholders, and the export currently reports `AccountingExportUnavailable` (6023). A failed move or copy reports `AccountingExportSaveFailed` (6024). Both are client-only codes.

## Reconciliation

The Reconciliation master page runs unified account/GL and cash checks and displays active exceptions in separate tabs. Row actions are Assign, Perform Reconcile, and Force Pass. Assign opens a dialog for an officer or auditor. Assigned staff use Assigned Reconciliation Tasks, which lists only their work and offers Perform Reconcile. Managers use Reconcile Proposals to accept or reject submitted proposals.

Perform Reconcile opens a case-specific stepper: choose the discrepancy, provide required findings/evidence, then review the suggested amount and correction preview before submitting. Cash and account/GL cases use their corresponding inputs and operational posting workflows. Submitted proposals are immutable and require manager review. Self-approval is allowed only when the proposer is the sole active Manager system-wide and has correction approval permission.

If an Account and GL or Cash assignment fails, the Assign investigator dialog shows the error and keeps the selected investigator and notes available for retry.

The Reconciliation navigation group also contains Verification. Its Account and GL and Cash tabs list posted corrections whose verification is pending or failed, with the source date, posting date, execution transaction, and last result. Assigned investigators see only their work; correction approvers see all verification tasks. Retry verification runs checks without another financial posting. Passed tasks leave the queue; failed tasks remain with the latest result. This queue includes interrupted verification even if the exception was already marked resolved by a check.

Approval appends linked transactions, accounting records, and GL entries atomically while preserving original entries. Cash-only custody corrections append cash movement records; financial cash corrections also post balanced accounting/GL entries. Verification reruns the relevant check; a passing result clears the exception. Force Pass is an authorized, reasoned decision for the observed source and prevents the exception from reappearing while that source remains unchanged.

Only one open business date is active for ordinary transactions. Starting a new date deactivates the prior date without requiring it to be closed first. Earlier dates remain open for investigation and approved historical corrections. EOD runs the unified check, requires final vault cash validation, then offers date close and the existing force-close request workflow. Summary revisions retain superseded versions for audit.

Bank Expense Recording captures a bank-funded operating expense, payee, purpose, and receipt (or reason no receipt is available). After manager approval, it posts a new expense transaction and balanced Bank Operating Expense/Cash on Hand accounting and GL entries, and records the corresponding cash movement.

## Cash reconciliation

The cash proposal stepper shows a counterpart/retained movement ID for duplicate, transfer and handoff discrepancies, and an accepted handoff ID for handoff corrections. These fields use the shared themed input components. The preview lists the change to every affected cash session. Transfer and handoff verification checks both positions; a missing non-vault count or remaining mismatch keeps verification failed. A vault awaiting its first count may pass proposal verification. Corrected movement amounts are totals, not adjustment deltas. Financial movement errors backed by a valid journal use incorrect-amount/wrong-position operations; custody pair errors use transfer/handoff operations. See [the server cash discrepancy rules](../bams.server/Documentation/BusinessRules.md#cash-discrepancy-decisions) for source requirements.

## Session Management

Session Management replaces Cash Reconciliation. The date filter defaults to the server's Myanmar calendar date. Officers see their assignments; managers and auditors see all selected-date sessions. Auditors review details read-only. Assigned Reconciliation Tasks remains a separate Reconciliation page.

Business Date Opening has three steps: today's read-only date and initial vault cash; optional officer schedule rows; review and submit. Add appears on the latest row and Remove on every row. Each row contains officer, Myanmar start/end times and positive starting cash. Empty schedules permit vault-only opening. Officer periods may overlap unopened, closed, or cancelled sessions, including rows in the same batch; overlapping Open or ClosePending sessions block creation. Adjacent periods are allowed. Each assignment reserves its own starting cash, and acceptance requires no other Open or ClosePending session for that officer and date. Opening today deactivates older dates without closing them. Opening, vault creation, schedules and reservations commit together. Today cannot be reopened after closure.

Managers add later schedules using the primary Create Sessions button and separate Session Creation page. Each batch is atomic. Starting cash is reserved against available vault cash. Accept Session activates the assigned schedule during its period and receives starting cash in one transaction. Cancel Schedule retains a Cancelled record with actor/time and releases the reservation. Cancelled schedules do not block EOD. Unaccepted schedules still expire automatically.

Session rows open Session Detail with metadata, explicitly linked transactions, movements, counts and cash requests. Action buttons do not trigger navigation. Request Cash collects a required reason and optional amount. Close Session opens Count and Handover tabs; nonzero cash requires a recipient. Count, closure and pending handoff are atomic. Authorized users can recount closed sessions while the date remains open. Discrepancies retain their reconciliation workflow.

Manager Cash Requests defaults to today with date/status filters and per-row Accept/Reject actions. Accept uses the requested amount immediately; an omitted amount prompts for an amount. Approval reserves vault cash until the officer accepts or rejects receipt in Session Detail.

Session Handoff Requests is available to all three roles. Only the selected recipient acknowledges or declines; authorized reassignment and history remain available. Today's officer recipients need an active same-date session at both submission and acknowledgement. Officer receipt creates paired transfers. Manager receipt returns teller cash to the source date's open vault. Auditor acknowledgement records custody without crediting the vault. Older inactive dates permit handover only to managers/auditors. Pending or declined handoffs block normal closure.

Older open dates support reconciliation, Run Check, counts, closure and existing request settlement. New activation, new cash requests and ordinary posting require today's active date. Counts, receipt decisions and handoff actions retain their own permission/state checks and work without an active session today. Ordinary transaction posting still requires today's activated teller session.

Focused page and editor ViewModels call typed client services. The server returns action eligibility and revalidates mutations under date-first locks. Opening and batch requests carry retry keys and expected dates to reject stale forms after midnight.

## End of Day

The EOD workspace uses five themed steps: Run checks, Vault cash, Readiness, Approval, and Close date. Loading a date resumes from persisted run status and the vault's saved count/session state; browsing steps never bypasses server checks. Pending transactions, including other-bank and NRC transfers, do not block closing solely because they are pending. The session readiness check blocks only Open and ClosePending sessions; Scheduled, Cancelled, and Closed sessions do not block it, regardless of closure timestamps. The vault step displays expected cash, the latest actual count and their difference. Recording the final vault count requires accepted handoffs, no pending cash funding/receipt or expense requests, and no reserved vault cash. Recording a mismatched count closes the vault session but leaves the cash exception blocking normal EOD. Readiness checks must be rerun after corrections. Manager recheck and approval remain separate actions, followed by an explicit normal Close date action.

Force Close is available in an expandable section on every step for eligible managers. It records a reason and the required manager set, counts the requester as an approver, and automatically closes in the final approval transaction (including sole-manager requests). Closed dates remain selected with their matching run and completion state. A load/refresh resumes pending approvals or completed closure. Remaining exceptions and pending proposals are preserved.

After force close, pending or newly investigated corrections post on the current active open date. Previews and review lists show the posting date alongside the source information. The original exception/session and finalized summaries remain linked to the closed date; no new cash payout occurs from today's session for an already-spent historical amount. A manager must start an active business date before approval can post. Verified current-date corrections provide resolution evidence for historical exceptions.

The `EndOfDayView` is the close workspace: it runs unified account/GL and cash reconciliation, displays exceptions in separate tabs, records final physical vault cash, and provides date close and the manager force-close request form. Starting a new date deactivates the previous one without requiring prior closure; any open date can remain under investigation while the active date proceeds through EOD. Normal close rechecks blockers and generates the GL close audit while holding the business-date lock, then makes the next business date available. Force close bypasses all EOD readiness, reconciliation, unresolved exception, pending proposal, and accounting-integrity blockers after every active user with `end_of_day_approval` at request time has approved. The initiating manager's request counts as their approval; when there is one eligible manager, that approval is sufficient. A reason, the required manager set, each approval identity and timestamp, and the blocker summary are retained on the EOD run. Force close still generates the EOD audit and daily summaries, recording actual accounting differences, and commits the close atomically. It does not resolve exceptions or approve proposals; pending proposals remain pending, and approved financial corrections for the closed source date post on the current active open date. EOD and Exception Center tables use the shared table and caption components. EOD is manually initiated; scheduled financial work and scheduled account reconciliation use the server's existing scheduler.

## Monthly accounting close alerts

The second day of each month at 00:00 Asia/Rangoon runs prior-month account maintenance and interest accumulation before generating `MonthlySummary` rows. If the month's final business date is still open, the scheduler fails with a readable cause after automatic retry attempts are exhausted. Managers with `scheduled_job_management` see the alert in the application header, navigate to the normal End of Day flow to close the date, then retry the same scheduled occurrence. Each request and attempt is retained by the server; the alert clears after a successful retry. Monthly totals use raw accounting entries, while previous-period openings prefer `MonthlySummary`, then later `DailySummary`, and then raw accounting history where no snapshots exist.

## Header notifications (bell)

Every signed-in user has a bell in the header. Its red badge counts **unread task notifications** only; failed scheduled operations turn the bell glyph red and are listed in their own section of the popup (shown only with `scheduled_job_management`), but are not counted. The desktop polls `GET api/notifications` every 15 seconds and again whenever the popup opens. Clicking a notification marks it read (`POST api/notifications/{id}/read`), closes the popup and opens its page with the record selected; the close icon only marks it read; "Mark all read" calls `POST api/notifications/read-all`. Read notifications are hidden, not kept as history. A notification never opens a page the sidebar would hide: `NotificationNavigation` applies the same permission rules and shows a message instead.

The server creates notification rows (`Notifications` table) inside the same transaction as the action that caused them, so a failed action never leaves a notification behind. The actor is never notified about their own action. Requests sent to a group (all managers, or managers and auditors) share a group key: as soon as one person acts, every other copy is marked read.

| Event | Recipients | Opens |
| --- | --- | --- |
| Teller session scheduled (Business Date Opening or Session Creation) | Officer | Session Detail |
| Session accepted | Scheduling manager | Session Detail |
| Scheduled session cancelled / expired unaccepted | Officer (expiry also the scheduling manager) | Session Management |
| Cash request submitted | All users with `end_of_day_approval` | Cash Requests (that request) |
| Cash request approved / rejected | Officer | Session Detail |
| Approved cash received / refused | Approving manager | Cash Requests |
| Cash handoff created on session close | Recipient | Session Handoff Requests (that handoff) |
| Handoff accepted | Sender | Session Handoff Requests |
| Handoff declined | Sender, all managers and auditors (`end_of_day_approval` or `audit`) | Session Handoff Requests |
| Handoff reassigned | New recipient; sender and previous recipient | Session Handoff Requests |
| Bank expense submitted / reviewed | All managers / the requester | Bank Expense Recording (that expense) |
| Exception assigned / reassigned | New investigator (officer or auditor) / previous investigator | Assigned Reconciliation Tasks / Reconciliation Checks |
| Correction proposal submitted (account/GL or cash) | All managers | Reconcile Proposals (that proposal) |
| Proposal approved | Proposer and investigator | Verification (that proposal) |
| Proposal rejected / out of date | Proposer and investigator | Assigned Reconciliation Tasks |
| Verification failed | Proposer and investigator | Assigned Reconciliation Tasks |
| Exception force-passed | Investigator and proposers of cancelled proposals | Reconciliation Checks |

Account/GL and cash proposals have separate id sequences, so their targets keep the kind (`AccountProposal`/`CashProposal`, `AccountVerification`/`CashVerification`). Target values are shared constants: `bams.server/Constants/NotificationConstants.cs` and `bams.desktop/Constants/NotificationTargets.cs`.

### Competing EOD close paths

A pending force-close request does not disable normal checks, review, approval or closure. The EOD view retains the pending force approval separately from the displayed normal run. If normal close succeeds, the request is cancelled and override operations deactivate. If force close succeeds first, unfinished normal runs stop. Reloads show the completed close, and attempted actions from an older page refresh its closed-date state. Financial reconciliation corrections then require a later active open business date; a manager must start it when none exists.

### Reconciliation source selection and manager review

Cash discrepancy inputs use editable, searchable themed selectors rather than manual source-ID fields. A server search narrows account/transaction numbers, movement types or IDs; each category returns at most 500 options. Selected records remain available across successive searches so a source and counterpart can be chosen independently. Movement choices are scoped to the exception's original session and supported discrepancy types; counterpart and destination evidence remain explicit. The form displays the selected original journal and invalidates its preview when source selections change.

Accept and Reject open the full manager review form. It shows original and proposed journal tables, customer before/change/after balances, both cash positions with expected and counted values, findings, evidence, posting date and review notes. The manager makes the final Accept/Reject decision in this form. Cash source changes disable acceptance and display the server warning; rejection remains available. Server approval always revalidates the source snapshot.

The final EOD step exposes persisted audit findings with raw/effective debit and credit, reconciliation status, missing journals, unbalanced raw/combined journals and waiver IDs. Refresh audit findings is read-only. Legacy batches without a stored findings snapshot are identified explicitly.

Visible EOD, reconciliation/assigned-task, proposal and verification views refresh their saved state every ten seconds. The shared Themes.RefreshAssist behavior stops timers on unload and skips hidden views or busy commands. EOD polling never reruns checks or clears in-progress count/reason fields. A completed close by another manager refreshes the selected date and stops obsolete close actions. Active manager review/assignment dialogs hold the parent busy gate so their evidence is not replaced while a decision is being entered. These are bounded polling updates, not push notifications.
