# P5c: sign-in page, last admin pages, older dialogs

Base: P5b (branch p5b-pages). Adapt: the design package's style, rebuilt in our code. No code merged from it.

## What changed
- **Sign-in page**: the package's layout (dark side with the product name and a short line, the form on the right;
  one column on a phone). Same fields, same login call, same Store ID memory and "login has ended" message.
  Improvements: the fields are a real form, so **Enter signs in**; each label is tied to its box; browsers can
  fill the email and password (autocomplete names).
- **Last four admin pages** (Opening data import, Shops & counters, Staff access, Settings): shared page head.
- **Older dialogs** (manager approval, void sale, credit over limit, collect payment, reverse collection, credit
  limit approval, opening due, supplier payment, resolve discrepancy, and the add/edit windows on Products,
  Variants, Categories, Brands, Customers, Suppliers, Supplier detail and the POS page): the shared window backdrop
  and box (same as the counter's payment window). Their fields, buttons and checks are unchanged.
- Emoji removed from "Print History" and the supplier search box (now the search icon).

## Not changed
- No logic, data, permission or backend change. Printed documents (A4 invoice/estimate, GST invoice, receipt,
  test print) and the invoice view are unchanged.

## Tests
- New `src/pages/P5c.test.tsx` (3 tests: sign-in by Enter with the same fields; admin page heads; dialog classes).
- Full frontend run in the workspace: 118 files, 512 tests.

## Evidence (synthetic)
- `P5c_before_login.png`, `P5c_after_login.png`, `P5c_after_login_phone.png`, `P5c_after_dialog.png` (Add customer).
