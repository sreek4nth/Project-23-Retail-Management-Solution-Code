# P1 - design base, menu and top bar (productization)

Authorized by the Product Lead's reviews of 28 Dec 2026 (collaborative UI/UX productization with Aliya). Joint
walkthrough on 29 Dec 2026: every screen **Adapt** - Aliya's style, rebuilt in this project's code. **No automatic
merge**: single parts were taken by hand from her design package (candidate `56fb6a41adac7fe4bcc5199cc4bed216c0ffc94a`,
`p23-ui-design-package`), read and adjusted here.

| Part | Source | What was done here |
|---|---|---|
| `src/index.css` | her `index.css` (design base: colours, sizes, page parts, tables, buttons, fields, notes, windows) | taken whole as the new base; this project's `.rms-data-table` kept; phone top bar fixed |
| `src/components/ui/Icon.tsx` | her icon set (drawn for the product, no library) | taken as is |
| `src/services/format/dates.ts` | her Indian date format | taken as is (used by the top bar) |
| `src/components/navigation.ts` | her idea of one menu list in 8 groups | **rewritten with this project's addresses and roles**: every role sees exactly the lines it saw before (test) |
| `src/components/Sidebar.tsx`, `Topbar.tsx` | her menu and top bar | adapted: our `roleLabel`, our shop texts, no new-tab lines |
| `src/components/ShopSwitcher.tsx` | her shop icon | icon only; texts unchanged |
| `src/pages/stock/StockTransfersPage.tsx` | her restyled page (trial page) | same calls and rules; a list that did not load now says so |

Not changed: addresses, server calls, calculations, rights, printed sheets, the counter (P2).

| Menu group | Lines (role) |
|---|---|
| Overview | Overview |
| Sales & returns | Counter, POS billing, Estimates, Deliveries, Operation status; Returns: overview, new, exchange, history |
| Inventory | Products, Categories, Brands, Units, Import (M); Stock overview (M), by place, current, ledger (O), low, minimum, damaged, valuation (O); transfer, count, entry (M), adjustments (M) |
| Purchases | Purchase orders, Direct purchase, Supplier documents (all M) |
| Customers & suppliers | Customers, Suppliers (M), Painters & commission (M) |
| Accounts & day close | My shift, DayBook (M), Daily reconciliation (O), Exceptions (M) |
| Reports | Business reports (M); owner reports (O) |
| Administration | Admin centre (M), Settings; shops (M), staff (O), opening import (O); scanners & printers (M), scanner test, test print; GST (M); audit (O), backup (O), support (O), import/export jobs (M); connections (M) |

M = owner and manager, O = owner only, others all roles - as before P1.

Tests: `navigation.test.ts` (8 groups; each role exactly its old lines; every line a real page; group of a page),
`Sidebar.roles.test.tsx` unchanged and passing, `StockTransfersPage.test.tsx` + "could not be loaded".
