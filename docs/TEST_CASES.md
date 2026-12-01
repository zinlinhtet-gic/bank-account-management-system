# Test case list — Bank Account Management System (BAMS)

Derived from `docs/BUSINESS_RULES_AND_WORKFLOWS.md` and the server/desktop module inventory (Auth, Users, Customers, Accounts, Transactions, Operations/CashOperations, CashHandoffs, FixedDeposits, InterestRates/InterestRateRules, FeeRates, BankPolicies, EndOfDay, ScheduledJobs, ReconciliationWorkflow/UnifiedReconciliation, Accounting, Notifications, PersonalPreferences, Audit, NRC, OtherBanks).

Each row is one test case: ID, Scenario, Expected Result. Group headers map to modules/workflows. Severity-worthy edge cases (limits, concurrency, permission boundaries) are included per section.

## 1. Authentication & session

| ID | Scenario | Expected result |
| --- | --- | --- |
| AUTH-01 | Login with valid username/password | Authenticated, token/session issued |
| AUTH-02 | Login with wrong password | Rejected, attempt counter increments |
| AUTH-03 | 5th consecutive failed login | Account locked for 5 minutes |
| AUTH-04 | Login attempt during lockout window | Rejected even with correct password |
| AUTH-05 | Login after lockout expires | Succeeds with correct credentials |
| AUTH-06 | Successful login resets failed-attempt counter | Counter returns to 0 |
| AUTH-07 | First login for newly created staff | Forced password change before any banking action |
| AUTH-08 | Login after manager resets a password | Forced password change before any banking action |
| AUTH-09 | Attempt banking operation without completing forced password change | Blocked until password changed |
| AUTH-10 | Logout | Session/token invalidated |
| AUTH-11 | Expired/invalid token used on any API call | 401/unauthenticated response |
| AUTH-12 | Role-gated endpoint called by a role without permission | 403/forbidden |
| AUTH-13 | Manager deactivates the last active manager account | Blocked — bank must retain at least one active manager |
| AUTH-14 | Manager deactivates an officer/auditor while other managers remain active | Allowed |
| AUTH-15 | Manager creates staff account with role assignment | Staff created with correct role and forced password change flag |
| AUTH-16 | Manager withdraws (revokes) a staff member's access | Staff can no longer log in |

## 2. Opening the branch for the day (vault & tellers)

| ID | Scenario | Expected result |
| --- | --- | --- |
| EOD-OPEN-01 | Manager opens today's business date with zero vault cash | Allowed, day opens with 0 |
| EOD-OPEN-02 | Manager opens today's business date with positive vault cash | Day opens with entered amount |
| EOD-OPEN-03 | Manager saves a preferred default opening amount, then opens a new day | Form pre-fills with saved default |
| EOD-OPEN-04 | Open day with teller assignment where end time precedes start time | Rejected |
| EOD-OPEN-05 | Open day with assignment times not falling on the business date | Rejected |
| EOD-OPEN-06 | Open day with assignment cash allocation of zero or negative | Rejected |
| EOD-OPEN-07 | Open day with cash allocation using more than 2 decimal places | Rejected |
| EOD-OPEN-08 | Sum of all teller allocations exceeds vault cash | Rejected, manager must correct before opening |
| EOD-OPEN-09 | Sum of all teller allocations equals vault cash exactly | Allowed |
| EOD-OPEN-10 | Manager opens day with no teller assignments | Allowed |
| EOD-OPEN-11 | Manager assigns an inactive/disabled officer to a Cash Session | Rejected |
| EOD-OPEN-12 | Officer accepts Cash Session within the stated time window | Allocation moves from vault to officer's Cash Session |
| EOD-OPEN-13 | Officer attempts to accept assignment before window starts | Rejected |
| EOD-OPEN-14 | Officer attempts to accept assignment after window ends | Rejected — assignment expired |
| EOD-OPEN-15 | Officer with another currently open Cash Session attempts to accept a second assignment | Rejected until prior Cash Session is finished |
| EOD-OPEN-16 | Officer with a Cash Session awaiting handover acceptance attempts to accept new assignment | Rejected |
| EOD-OPEN-17 | Manager schedules a replacement assignment after an officer misses their window | Allowed |
| EOD-OPEN-18 | Vault "available cash" calculation while some allocations are pending acceptance | Reserved amounts excluded from available, still shown in total vault |
| EOD-OPEN-19 | Opening a new business date while an earlier date is still open | Allowed; earlier date remains open and unaffected |
| EOD-OPEN-20 | Officer accepts Cash Session, then vault available cash recalculates | Vault total decreases by accepted amount; Cash Session balance increases |

## 3. Customer registration & KYC

| ID | Scenario | Expected result |
| --- | --- | --- |
| CUST-01 | Register customer aged 18+ with valid NRC | Accepted |
| CUST-02 | Register customer under 18 | Rejected — minimum age violation |
| CUST-03 | Register foreign customer with passport number | Accepted |
| CUST-04 | Register citizen without NRC number | Rejected |
| CUST-05 | Register customer with NRC/passport duplicating an existing customer | Rejected — duplicate identity |
| CUST-06 | Attach identity document to wrong customer record | Should not be possible / validation prevents mismatch |
| CUST-07 | Manager approves KYC for a fully documented customer | Customer marked verified |
| CUST-08 | Manager rejects KYC | Customer marked not verified; account opening blocked |
| CUST-09 | Attempt to open account where one holder is not yet verified | Rejected |
| CUST-10 | Officer registers customer without an active Cash Session | Allowed (registration doesn't require Cash Session) |

## 4. Account opening

| ID | Scenario | Expected result |
| --- | --- | --- |
| ACC-01 | Open individual account for a verified customer | Succeeds, one owner recorded |
| ACC-02 | Open joint account with two different verified holders, shares summing to 100% | Succeeds |
| ACC-03 | Open joint account with shares not summing to 100% | Rejected |
| ACC-04 | Open joint account with same customer listed as both holders | Rejected |
| ACC-05 | Open joint account without designating a primary holder | Rejected |
| ACC-06 | Open joint account without a signing instruction | Rejected |
| ACC-07 | Open account for product requiring referrers, with referrers who are not distinct existing accountholders | Rejected |
| ACC-08 | Open account for product requiring referrers, with valid distinct referrers | Succeeds |
| ACC-09 | Open account for product requiring prerequisite product the customer doesn't hold | Rejected |
| ACC-10 | Open account for product allowing zero opening balance, no cash tendered | Succeeds, account created with 0 balance |
| ACC-11 | Open account for product requiring positive opening deposit, with officer's Cash Session closed/inactive | Rejected — no active Cash Session |
| ACC-12 | Open account for product requiring positive opening deposit, with active Cash Session | Succeeds — Cash Session's cash and customer balance both increase |
| ACC-13 | Open account missing a required document, no eligible copy available | Rejected until document supplied |
| ACC-14 | Open account where required document exists unexpired on another account of same holder | Document copied into new account automatically |
| ACC-15 | Open account where eligible document copy has expired | Rejected, must supply fresh document |
| ACC-16 | Open account below product's minimum opening deposit | Rejected |
| ACC-17 | Successful account opening | Account number generated; owners, documents, opening deposit recorded atomically |

## 5. Account maintenance (status & joint holders)

| ID | Scenario | Expected result |
| --- | --- | --- |
| ACC-M-01 | Authorized officer updates joint holders' ownership shares (still summing to 100%) | Succeeds |
| ACC-M-02 | Update joint holder shares not summing to 100% | Rejected |
| ACC-M-03 | Attempt to change account owners via joint-holder edit | Rejected — out of scope for this operation |
| ACC-M-04 | Update signing instruction for joint account | Succeeds |
| ACC-M-05 | Freeze an active account | Succeeds |
| ACC-M-06 | Suspend an active account | Succeeds |
| ACC-M-07 | Reactivate a frozen/suspended account | Succeeds |
| ACC-M-08 | Attempt deposit/transfer into a frozen account | Rejected |
| ACC-M-09 | Attempt withdrawal/transfer from a suspended account | Rejected |
| ACC-M-10 | Reactivate dormant account via an eligible teller transaction | Account becomes active |
| ACC-M-11 | Attempt to reopen/modify a closed account | Rejected — closed is final |
| ACC-M-12 | View account statement and status history | Returns accurate chronological record |

## 6. Deposits, withdrawals, internal transfers

| ID | Scenario | Expected result |
| --- | --- | --- |
| TXN-01 | Deposit cash into account whose product accepts deposits, with active Cash Sessionl | Customer balance and Cash Session's cash both increase by amount |
| TXN-02 | Deposit into product/account that doesn't accept deposits (e.g., closed FD-linked account) | Rejected |
| TXN-03 | Withdraw within available balance, within product's minimum balance/withdrawal limit, sufficient Cash Session's cash | Succeeds, balance and Cash Session's cash both decrease |
| TXN-04 | Withdraw that would breach product minimum balance | Rejected |
| TXN-05 | Withdraw exceeding product withdrawal limit | Rejected |
| TXN-06 | Withdraw amount exceeding Cash Session's available cash | Rejected |
| TXN-07 | Withdraw exceeding account's available balance | Rejected |
| TXN-08 | Internal transfer between two different eligible accounts | Debits sender, credits recipient atomically |
| TXN-09 | Internal transfer attempted with same account as sender and recipient | Rejected |
| TXN-10 | Internal transfer attempted against frozen/suspended/closed account on either side | Rejected |
| TXN-11 | Internal transfer where accounts share a holder | No fee charged |
| TXN-12 | Internal transfer where accounts do not share a holder | Fee applied per product/fee rules |
| TXN-13 | Deposit/withdrawal/transfer attempted by officer with no open Cash Session | Rejected |

## 7. Interbank transfers

| ID | Scenario | Expected result |
| --- | --- | --- |
| XFER-01 | Interbank transfer with sufficient balance | Sender charged amount + fee + tax, status set to pending |
| XFER-02 | Fee/tax calculation: fee = 100 + 1% capped at 800, 5% tax on capped fee | Matches documented example (100,000 sent → 840 fee, balance 199,160) |
| XFER-03 | Insufficient balance to cover amount + fee | Rejected |
| XFER-04 | Authorized officer/manager records settlement for a pending transfer | Status becomes settled; no refund created |
| XFER-05 | Authorized officer/manager records failure for a pending transfer | Linked refund created for principal + original fee; balance restored to pre-transfer amount |
| XFER-06 | Query transaction history for a pending transfer | Shows status, references, and any refund |
| XFER-07 | Unauthorized role attempts to record settlement/failure | Rejected — forbidden |
| XFER-08 | Attempt to settle/fail a transfer twice | Second attempt rejected/no-op |
| XFER-09 | Pending interbank transfer exists at day close | Does not by itself block normal day closing |

## 8. NRC pickup transfers

| ID | Scenario | Expected result |
| --- | --- | --- |
| NRC-01 | Sender funds NRC pickup from an account with sufficient balance | Balance debited, pickup recorded, branch/other-bank payout destination recorded |
| NRC-02 | Sender funds NRC pickup with cash | Cash Session's cash increases, pickup recorded |
| NRC-03 | Branch staff pay out pickup after correct identity + pickup code | Cash paid / eligible account credited, pickup closed |
| NRC-04 | Branch staff enter incorrect pickup code | Rejected, attempt counter increments |
| NRC-05 | Repeated incorrect code/identity checks reach attempt limit | Pickup blocked; staff must cancel and refund |
| NRC-06 | Cancel and refund a blocked pickup | Refund issued to original funding method (account credited or cash notes) |
| NRC-07 | Reissue an eligible pending pickup code after expiry | New code generated, pickup remains valid |
| NRC-08 | Attempt reissue on an ineligible/non-expired pickup | Rejected |
| NRC-09 | Other-bank payout destination recorded | Staff records that bank's payout outcome; status updates accordingly |

## 9. Savings interest

| ID | Scenario | Expected result |
| --- | --- | --- |
| INT-01 | Full qualifying month with balance covered by a configured rate tier | Interest = qualifying balance × annual rate / 12, recorded as accrual |
| INT-02 | Balance falls outside all configured rate tiers for the month | No accrual for that month |
| INT-03 | Balance crosses tier boundaries mid-month (partial month) | Only eligible full months accrue per documented rule |
| INT-04 | Multiple tiers configured with different rates for different balance ranges | Correct tier applied based on qualifying balance |
| INT-05 | Accrued interest later paid out | Recorded as a distinct payment from the accrual |

## 10. Fixed deposits

| ID | Scenario | Expected result |
| --- | --- | --- |
| FD-01 | Open fixed deposit with term and maturity instruction, eligible individually-held payout account | Succeeds |
| FD-02 | Open fixed deposit with payout account not individually held by primary holder | Rejected |
| FD-03 | Attempt ordinary teller deposit directly into a fixed deposit's linked account | Rejected — FD not reachable by normal teller ops |
| FD-04 | Attempt ordinary withdrawal/transfer directly out of fixed deposit's linked account | Rejected |
| FD-05 | Customer updates maturity instruction before settlement | Succeeds |
| FD-06 | Maturity — "pay everything out" | Principal + interest paid to payout account; deposit and its account close |
| FD-07 | Maturity — "renew principal" | Interest paid to payout account; new term starts for principal |
| FD-08 | Maturity — "renew principal and interest" | Full balance starts new term |
| FD-09 | Maturity reached but payout account temporarily unavailable (frozen/closed) | Maturity processing waits until account usable |
| FD-10 | Manager requests early-withdrawal quote | Quote shows interest kept vs. forfeited at early-withdrawal rate |
| FD-11 | Early withdrawal example: 365,000 principal, 30 days @10%/yr, 4% early rate | Customer keeps 1,200, gives up 1,800, payout = 366,200 |
| FD-12 | Complete early withdrawal | Net amount paid to payout account; deposit closes |
| FD-13 | Scheduled job detects fixed deposits due for maturity | Automatically flagged/processed per configured instruction |

## 11. Fees & charges

| ID | Scenario | Expected result |
| --- | --- | --- |
| FEE-01 | Monthly maintenance charge accrues | Recorded monthly |
| FEE-02 | Maintenance charges collected at quarter end | Collected correctly in the correct quarter |
| FEE-03 | Insufficient funds to collect maintenance/dormant charge | Unpaid charge remains recorded for later collection, no negative balance forced |
| FEE-04 | Dormant-account penalty accrues monthly | Recorded monthly |
| FEE-05 | Fee rate/charge configuration change takes effect only from its configured effective date | Transactions before effective date use old rate; after use new rate |

## 12. Branch cash handling — requests & expenses

| ID | Scenario | Expected result |
| --- | --- | --- |
| CASH-01 | Officer with open Cash Session, requests more cash with a note/amount | Request created |
| CASH-02 | Manager approves request for a different amount than requested | Approved amount reserved in vault |
| CASH-03 | Manager rejects cash request | Reserved cash (if any) released back to vault |
| CASH-04 | Officer confirms receipt of approved cash | Responsibility moves to officer's Cash Session |
| CASH-05 | Transfer cash between two eligible open Cash Sessions | Same amount recorded leaving one Cash Session and entering the other |
| CASH-06 | Expense request against an officer's own open Cash Session | Allowed, officer identifies amount/payee/purpose + receipt (or reason for missing receipt) |
| CASH-07 | Expense request against the vault | Only a manager can submit |
| CASH-08 | Manager approves expense with review note | Expense recorded, expected cash reduced |
| CASH-09 | Manager rejects expense | No cash impact |
| CASH-10 | Sole active manager approves their own submitted expense | Allowed |
| CASH-11 | Non-sole manager attempts to approve their own submitted expense | Rejected — requires a different manager |
| CASH-12 | Expense request missing a receipt and missing an explanation | Rejected |

## 13. Cash Session handover

| ID | Scenario | Expected result |
| --- | --- | --- |
| HAND-01 | Officer counts zero cash at shift end | Cash Session closes immediately |
| HAND-02 | Officer counts remaining cash and selects another eligible officer as recipient | Cash passes to recipient's Cash Session same date on acceptance |
| HAND-03 | Officer counts remaining cash and selects a manager as recipient | Vault receives counted amount on acceptance; difference from expected stays with original Cash Session |
| HAND-04 | Officer counts remaining cash and selects an auditor as recipient | Auditor takes responsibility for the cash on acceptance |
| HAND-05 | Officer attempts to take a payment while handover awaits acceptance | Rejected |
| HAND-06 | Officer attempts to submit a second count while handover awaits acceptance | Rejected |
| HAND-07 | Recipient declines the handover | Cash Session reopens; officer can count again and submit a fresh handover |
| HAND-08 | Recipient accepts the handover | Cash Session closes |
| HAND-09 | Auditor selects whole handovers for one open date and names a receiving manager to return cash | Return request created |
| HAND-10 | Only the named manager attempts to accept the auditor's return | Succeeds, vault receives the cash |
| HAND-11 | A different manager attempts to accept the auditor's return | Rejected |
| HAND-12 | Manager declines auditor's return request | Cash remains with auditor |
| HAND-13 | Auditor submits return request but manager has not yet accepted | Cash still shows as held by auditor |

## 14. Reconciliation & difference investigation

| ID | Scenario | Expected result |
| --- | --- | --- |
| REC-01 | System/reviewer finds a difference between transactions, accounting records, and counted cash | Finding created and assignable to an investigator |
| REC-02 | Reviewer assigns a finding to an investigator | Investigator notified / sees assignment |
| REC-03 | Investigator proposes a counting-mistake correction | Corrected count proposal created |
| REC-04 | Investigator proposes remedy for omitted withdrawal / duplicated cash movement / wrong account / missing accounting entry / genuine shortage | Correct remedy type recorded with evidence |
| REC-05 | Manager approves investigator's proposal | Correction applied; original records retained |
| REC-06 | Manager rejects investigator's proposal | Finding remains open for further investigation |
| REC-07 | A manager reviews their own proposed correction (not sole manager) | Rejected — requires a different manager |
| REC-08 | Sole active manager with approval authority reviews own proposal | Allowed |
| REC-09 | Approved correction still fails final check | Staff must reopen evidence and repeat check without moving money twice |
| REC-10 | Manager records a reason to accept a finding "as is" (exception) | Finding marked accepted-as-is |
| REC-11 | Underlying evidence changes after an accepted-as-is decision | Finding can return to investigation |
| REC-12 | Example full flow: officer starts with 200,000, receives 50,000 deposit, hands off 245,000 | 5,000 difference flagged on Cash Session; approved correction (if 250,000 physically confirmed) moves difference to vault, customer balance unaffected at 50,000 |
| REC-13 | Recording a higher count than actually delivered to conceal a shortage | Must be prevented/flagged — count must reflect actual physical cash |

## 15. Closing the business day

| ID | Scenario | Expected result |
| --- | --- | --- |
| CLOSE-01 | Manager records final physical vault count after all custody/funding/expense decisions settled | Count recorded |
| CLOSE-02 | Attempt final count while a Cash Session is still open or cash awaiting handover | Blocked until officer counts and recipient accepts/declines-recounts |
| CLOSE-03 | Attempt close while an auditor still holds cash | Blocked until auditor requests return and manager confirms receipt |
| CLOSE-04 | Attempt close while cash is reserved or an expense awaits review | Blocked until receipt/approval/rejection/eligible cancellation completes |
| CLOSE-05 | Attempt close while an approved correction's result still fails check | Blocked until investigator/manager resolves |
| CLOSE-06 | Attempt close with vault count missing or accounting difference unresolved | Blocked |
| CLOSE-07 | All day-close prerequisites satisfied, authorized reviewing manager approves | Date closes after final check |
| CLOSE-08 | Pending interbank transfer or NRC pickup exists at close time | Does not by itself block normal closing |
| CLOSE-09 | Force close invoked with a reason and agreement from every designated manager | Date closes despite outstanding issues; closing record retains outstanding issues |
| CLOSE-10 | Force close attempted without a reason | Rejected |
| CLOSE-11 | Force close attempted with only partial manager agreement | Rejected |
| CLOSE-12 | Force close used while auditor cash-return for that date is still pending | Should be flagged — normal auditor return process requires the date to stay open; managers should settle custody first |
| CLOSE-13 | Financial correction made after date closed | Must use a later active business date |
| CLOSE-14 | Open an earlier date for investigation while today's date is also open | Both dates independently open; opening today doesn't close/erase yesterday |

## 16. Monthly closing

| ID | Scenario | Expected result |
| --- | --- | --- |
| MCLOSE-01 | Request monthly close while an earlier business date is still open | Rejected — manager must finish that day's closing first |
| MCLOSE-02 | Request monthly close with prior period closed and all days closed | Succeeds: processes maintenance and interest, prepares monthly accounting summary |
| MCLOSE-03 | Scheduled job checks for overdue teller assignments | Correctly flags/handles overdue assignments |
| MCLOSE-04 | Scheduled job checks for due fixed deposits | Correctly flags/processes matured deposits |
| MCLOSE-05 | Old account-opening deposit missing only from teller's cash history — authorized repair | Restores link after original transaction/Cash Session identified; customer not charged again |
| MCLOSE-06 | Unauthorized role attempts the repair operation | Rejected |

## 17. Reports, audit, notifications

| ID | Scenario | Expected result |
| --- | --- | --- |
| REP-01 | Staff trace a customer transaction from statement to accounting entries | Full trace available |
| REP-02 | Manager/auditor inspects bank day/month summary | Accurate summary returned |
| REP-03 | Manager looks up interest earned, fees, and fixed-deposit maturities | Accurate aggregated data returned |
| REP-04 | Audit history query for who made a decision and when | Correct actor and timestamp returned |
| REP-05 | Staff member receives a notice requiring attention | Notification delivered to correct responsible person |
| REP-06 | Staff reads a notice | Notice marked read; decision/action still pending for the responsible person |
| REP-07 | Attempt accounting Excel export | Unavailable in this version — confirm graceful handling, not a crash |
| REP-08 | Staff views accounting report in-app | Report renders correctly |
| REP-09 | Staff records interbank settlement/payout outcome before actual confirmation from other bank | System accepts recorded outcome but branch still needs external confirmation — verify no false "complete" guarantee is implied |

## 18. Personal preferences

| ID | Scenario | Expected result |
| --- | --- | --- |
| PREF-01 | GET editable preferences for a role that may edit "Default Vault Opening" | Returns list including that setting |
| PREF-02 | GET editable preferences for a role with none editable (per Settings table) | Returns empty list; UI should hide screen |
| PREF-03 | Update "Default Vault Opening" with enabled=true and a valid amount | Saved; reflected on next GET |
| PREF-04 | Update "Default Vault Opening" with enabled=false | Saved as disabled, value ignored on vault-open form |
| PREF-05 | Update preference with invalid/negative amount | Rejected |
| PREF-06 | Any authenticated user calls GET/PUT preferences endpoints | Allowed to call; actual editability still governed by Settings table, not a permission claim |

## 19. Desktop client — installer & update (manual/packaging checks)

| ID | Scenario | Expected result |
| --- | --- | --- |
| INST-01 | Install via generated installer as a standard (non-admin) Windows account | Succeeds without elevation |
| INST-02 | Launch app from Start menu shortcut | App opens |
| INST-03 | Launch app from optional desktop shortcut (if task selected) | App opens |
| INST-04 | Client connects to configured deployed HTTPS API (not localhost) | Confirmed via login/test request |
| INST-05 | Login, forced password change, role-based pages, normal operations against test API | All function correctly on clean machine |
| INST-06 | Simulate API outage while app running | Readable error shown; app does not crash/terminate |
| INST-07 | Install newer version over existing install with app closed | Upgrade succeeds; one Start Menu/Apps entry remains |
| INST-08 | Attempt to install an older version over a newer installed version | Setup blocks downgrade with a message |
| INST-09 | Reinstall same version | Treated as repair |
| INST-10 | Uninstall via Settings > Apps > Installed apps | Binaries and shortcuts removed; logs under %LOCALAPPDATA%\BAMS\Logs retained |
| INST-11 | Fonts/layout/file dialogs/downloads/exports on a machine without separately installed .NET runtimes | Work correctly (self-contained package) |
| INST-12 | Checksum of distributed installer matches published SHA256 | Matches |
| INST-13 | App diagnostic logging enabled per `Properties["Debug Log"]` | Log file created under %LOCALAPPDATA%\BAMS\Logs with expected naming |
| INST-14 | Repeated failed login attempts during packaging QA | Respects HTTP 429 / 5-minute lock, doesn't hammer server |

## 20. Cross-cutting / negative & security

| ID | Scenario | Expected result |
| --- | --- | --- |
| SEC-01 | Attempt any write operation using a role lacking the specific permission (e.g., officer attempts manager-only approval) | 403 Forbidden, server-side enforced regardless of UI state |
| SEC-02 | Send negative or zero amount to any monetary endpoint (deposit, withdrawal, transfer, expense, cash request) | Rejected with validation error |
| SEC-03 | Send amount with more than 2 decimal places to any monetary endpoint | Rejected |
| SEC-04 | Replay/duplicate a transaction request (idempotency) | No duplicate posting of funds |
| SEC-05 | Concurrent withdrawal requests racing against the same balance/Cash Session's cash | No overdraft/over-withdrawal allowed; one succeeds or both partially succeed correctly within limits |
| SEC-06 | Disabled/hidden client-side UI control bypassed via direct API call | Server still rejects per business rule |
| SEC-07 | Error responses for business-rule violations | Return stable `MessageCode`, not raw exception/stack trace |
| SEC-08 | Logs for authentication, transactions, and preferences | Never contain passwords, tokens, PINs, or full card numbers |

## 21. Business date and teller assignments

| ID | Scenario | Expected result |
| --- | --- | --- |
| DAY-01 | Open the branch after midnight in Myanmar while the UTC date is still the previous day | The opening and teller assignments use the new Myanmar business date |
| DAY-02 | Override a saved opening default of 1,000,000 MMK with a physical count of 950,000 MMK and open without assignments | The vault opens with 950,000 MMK available to assign |
| DAY-03 | Submit a branch opening with two assignments, one valid and one with identical start and end times | Validation identifies the invalid window. The date stays unopened and neither allocation is reserved |
| DAY-04 | Open with 1,000,000 MMK and no assignments, then assign 200,000 MMK to an officer | Before acceptance the vault holds 1,000,000 MMK with 800,000 available. After acceptance the vault holds 800,000, all available, and the Cash Session holds 200,000 |

## 22. Customer and product eligibility

| ID | Scenario | Expected result |
| --- | --- | --- |
| ELIG-01 | Register an otherwise eligible customer the day before their 18th birthday, then on their birthday | The first registration fails the age check. The second succeeds |
| ELIG-02 | Register a foreign customer with all required details except the passport number | Registration requires the missing passport number |
| ELIG-03 | Open a joint account when an eligible, unexpired required document is on file only for the secondary holder | Staff can copy the document from that holder into the new account record |
| ELIG-04 | Before fixed-deposit settlement, change the payout instruction to another eligible account held individually by the primary holder, then settle under the pay-everything-out instruction | The newly selected account receives the principal and interest. The original payout account receives no credit |

## 23. Cash custody and expense review

| ID | Scenario | Expected result |
| --- | --- | --- |
| CUSTODY-01 | An officer with an opened Cash Session requests cash with a note and leaves the amount blank. The manager approves 30,000 MMK from an available vault balance of 100,000 | Approval leaves 100,000 MMK in the vault with 70,000 available. On confirmed receipt the vault holds 70,000 and the officer's Cash Session increases by 30,000 |
| CUSTODY-02 | An officer submits an expense against another officer's opened Cash Session | The request is rejected and both Cash Session balances stay unchanged |
| CUSTODY-03 | An officer submits an otherwise complete expense against their own opened Cash Session with a reason for the missing receipt. A manager approves it with a review note | The explanation satisfies the receipt requirement. Approval reduces expected cash in that Cash Session by the expense amount |
| CUSTODY-04 | An auditor holds handovers of 20,000 and 30,000 MMK for one open date. The auditor returns only the whole 20,000 MMK handover and the named manager accepts | The vault receives 20,000 MMK. The auditor retains responsibility for the separate 30,000 MMK handover |
| CUSTODY-05 | An auditor attempts to include handovers from two different open dates in one return | The return cannot be submitted with mixed dates. Both handovers remain in the auditor's custody |

## 24. Deferred settlement and collection

| ID | Scenario | Expected result |
| --- | --- | --- |
| DEFER-01 | A sender with 300,000 MMK sends 100,000 MMK with a total fee including tax of 840 MMK. Close the date normally while the transfer is pending, then record confirmed failure on a later open date | With no intervening activity the sender's balance goes from 199,160 to 300,000 MMK. History retains the original transfer and its linked 100,840 MMK refund |
| DEFER-02 | A fixed deposit matures with a pay-everything-out instruction while its payout account is frozen. Reactivate the payout account and process the waiting maturity | Payout waits during the freeze. Settlement credits principal and interest once and closes the fixed deposit and its account |
| DEFER-03 | A dormant-account penalty remains unpaid for insufficient funds. Sufficient funds are available at the next eligible collection | The previously unpaid charge is collected and ceases to be outstanding |
