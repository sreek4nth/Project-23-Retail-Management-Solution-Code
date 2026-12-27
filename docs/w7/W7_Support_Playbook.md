# W7 support playbook

For the shop staff, the owner and the support person. NR-25 (support handover), W7-02. Commercial terms (hours,
response times, warranty length) are **not** set here: they come from the agreed contract. Values marked
UNRESOLVED are filled at handover.

## 1. Contacts

| Role | Name | Phone / channel | Hours |
|---|---|---|---|
| Shop owner (decides pause / rollback) | UNRESOLVED | | |
| Support owner (first call) | UNRESOLVED | | |
| Engineer (Sreekanth) | Sreekanth | UNRESOLVED | |
| Product Lead | UNRESOLVED | | |
| Accountant (opening balances, GST questions) | Nandu's CA | UNRESOLVED | |
| Hardware (printer, scanner, computer) | Sahir / vendor | UNRESOLVED | |

## 2. Severity

| Level | Meaning | Example | First answer |
|---|---|---|---|
| S1 | Billing stopped for the shop | server down, database error on every bill | at once, by phone |
| S2 | One function or one counter stopped; work-around exists | printer down, returns failing | same day |
| S3 | Wrong figure or text, no stop | a report total looks wrong | within the agreed time |
| S4 | Question or wish | "can the receipt show X" | change request (section 5) |

Response times per level: UNRESOLVED (contract).

## 3. First questions for any problem

1. Which screen, which shop and counter, which login, what time?
2. The exact message on screen (photo).
3. For a bill: the **operation ID** or invoice number (Admin centre → Find a record).
4. Is it one counter or every counter? Can another login do it?

## 4. Common situations

### 4.1 A bill says "result not recorded" / the network dropped during Complete
Do **not** type the bill again. Admin centre → Find a record (operation ID) → **Check the bill**.
Saved → print it. Not saved → press Complete again on the same bill (same ID; it can never post twice).
Still saving → wait one minute and check again.

### 4.2 Server not answering (screens show errors or "Loading" everywhere)
1. On the shop computer: is the server window open? Restart with `Start-BoutiquePOS.ps1` (or the agreed service).
2. Check `http://localhost:5210/health/ready` → `"status":"ready"`, `"database":"connected"`.
3. Not back in 15 minutes → S1: call support; bill on paper meanwhile; enter the paper bills later in order.

### 4.3 Printer or scanner swap
1. Use typed item search (F2) while the scanner is out; bills are not affected.
2. New device: Administration → Scanners & printers → add or edit the profile (each change is a new version).
3. Scanner test page: scan real labels; Test print: check width and alignment.
4. Reprint missing receipts from Previous bills (numbered copy).

### 4.4 Wrong price, stock or balance noticed
Do not edit or delete bills (invoices stay unchanged). Record it (section 5). Stock: count and post an adjustment
with a reason. Balances: a correction only with the owner and the accountant.

### 4.5 A staff member leaves or a login is misused
Owner: Staff Access → Staff logins → **Switch off** with a reason. Their open session stops at the next click.
Bills and history stay.

### 4.6 Restore from backup
Only on the owner's decision. Follow `docs/w6/Backup_and_Recovery_Runbook.md` section 4: restore into a copy first,
check the counts, then point the server at the restored database. Bills made after that backup are re-entered from
paper. Record the restore on the Backup page.

### 4.7 Safe retry
Every posting (sale, return, stock entry, receipt, payment) has an ID. Sending the same posting again returns the
first result. Never "retype to be sure"; always check first (4.1).

## 5. Defects and changes

| Kind | Where | Who decides |
|---|---|---|
| Defect (it does not do what was accepted) | `W7_Defect_Change_Log.csv`, severity, steps, operation ID, screenshot | support owner triages; engineer fixes within warranty |
| Change (new or different behaviour) | same log, type = Change | Product Owner and customer; outside warranty unless agreed |

No new scope inside warranty (W7 exclusion). A fix is released only as a new tested commit with CI green and a
recorded backup before the update.

## 6. Incident triage rehearsal (training)
Walk through 4.1, 4.2, 4.3 and 4.6 with the owner and one cashier on a synthetic copy. Record date and names in the
training sign-off.
