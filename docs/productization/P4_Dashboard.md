# P4: dashboard

Base: P3 (branch p3-purchases). Adapt: the design package's dashboard layout, rebuilt in our code. No code merged from it.

## What changed
- Page head: "Welcome, name", today's date, and two buttons: **My shift** and **Open counter**.
- Two columns: the figures on the left, **Needs attention** on the right (one column on a narrow screen).
- Owners and managers keep the W5 slice 5 figures (scope choice, posted records only, each card opens its report),
  now as compact cards; the top products list is a normal table.
- A cashier keeps the counter figures (today, week, month) in the same compact cards.
- **Needs attention** lists only the work it watches, each line opening the page where it is done:
  low stock; for owners/managers also purchase orders awaiting approval, **supplier bills to check** (new line:
  bills taken in or needing review, from the existing supplier document list counts) and unresolved sync errors.
  An empty box says "Nothing waiting." and names what it checked, so it is not read as "all is well" in general.
- `KpiCard` (also used by the report pages) now has the same compact look; same props, plus optional `to`.

## Not changed
- No figure is new or worked out differently; same services, same scope rules, same drill-down links.
- A cashier still asks for no manager data (test extended: no supplier document call either).
- No backend change.

## Tests
- New `src/pages/P4Dashboard.test.tsx` (3 tests); `DashboardPage.roles.test.tsx` extended.
- Full frontend run in the workspace: 115 files, 437 tests.

## Evidence (synthetic mock data)
- `P4_before_dashboard.png`, `P4_after_dashboard.png` (owner, 1366 × 768), `P4_after_dashboard_cashier.png`, `P4_after_dashboard_1024.png`.
