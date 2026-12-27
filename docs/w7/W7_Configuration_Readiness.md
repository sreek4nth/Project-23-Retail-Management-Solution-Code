# W7 first-day configuration readiness

Release gate G-15 ("pinned first-day configuration"). Every value comes from the customer or the accountant; none is
invented here. A setting left at its default keeps today's behaviour. Fill the "Approved value" column at the Go
decision; tick when set on the shop system and checked.

## 1. Server and environment

| Item | Approved value | Set and checked |
|---|---|---|
| Release commit (Admin centre → This build) | | |
| `ASPNETCORE_ENVIRONMENT` = Production | | |
| Database connection (local only; password typed, never in a file in Git) | | |
| `Jwt__Secret`: a new random value for this shop, kept outside Git | | |
| SQL command log level = Warning | | |
| Time zone of the shop computer = India (IST) | | |
| Daily backup task time and second copy place (DEC-10d) | | |

## 2. Organisation

| Item | Approved value | Set and checked |
|---|---|---|
| Legal entities and GSTIN of each (DEC-01e) | | |
| Shops (code, name, entity), godowns, counters | | |
| Invoice series per entity (DEC-01e; today one series) | | |
| GST settings (business name, address, GSTIN of the main entity) | | |
| HSN codes and GST rates of the items | | |

## 3. Staff (DEC-12)

| Item | Approved value | Set and checked |
|---|---|---|
| Owner logins (named persons) | | |
| Managers and their shops | | |
| Cashiers and their shops and capabilities | | |
| Demo / rehearsal logins switched off | | |
| Support access: who, until when | | |

## 4. Settings (Settings screen; current keys)

| Key | Default | Approved value | Set and checked |
|---|---|---|---|
| `receipt.footer_text` | empty | | |
| `print.default_format` | thermal | | |
| `print.receipt_width` | 80mm | | |
| `print.reprint_reason_required` | false | | |
| `payments.upi_payee_vpa`, `payments.upi_payee_name` (merchant QR, G-12) | empty | | |
| `cash.denomination_count` | optional | | |
| `catalog.brand_required` (DEC-06) | false | | |
| `billing.cashier_can_choose_rate` | false | | |
| `catalog.rate_name_1..5` (DEC-03) | Rate 1..5 | | |
| `purchase.free_goods_cost`, `purchase.charges_allocation`, `purchase.gst_in_cost`, `purchase.allocation_remainder` (DEC-04) | not_set | | |
| `documents.pdf_text_reading`, `documents.ocr` | off | | |
| `bulk.max_import_rows` | 5000 | | |
| `backup.frequency`, `backup.retention_days` (DEC-10d) | not_set, 0 | | |
| `ui.page_size`, `ui.theme` | 25, system | | |

## 5. Devices

| Item | Approved value | Set and checked |
|---|---|---|
| Printer model, paper width, profile tested (G-08) | | |
| Scanner model, profile (prefix / end key / repeat window), tested with real labels (G-09) | | |
| UPI QR picture uploaded and checked by a test payment display | | |

## 6. Opening data (DEC-10c)

| Item | Approved total | Imported total | Checked by |
|---|---|---|---|
| Customers / customer dues | | | |
| Suppliers / supplier dues | | | |
| Opening stock quantity and value per shop / godown | | | |
