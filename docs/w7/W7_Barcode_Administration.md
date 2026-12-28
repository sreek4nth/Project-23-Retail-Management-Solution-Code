# W7-4 Barcodes of existing items (GAP-W7-003)

Authorized in the review of the W7 corrections (28 Dec 2026, section 2.1) as a bounded correction inside the
productization exercise. Before W7-4 a barcode could only be written by the catalog import when it created a new
item; items made by hand, or packs whose maker changed the barcode, could not be scanned by their barcode.

## How to use it (Owner or Manager)

Products -> open the product -> **Barcodes** on the item's row.

| To | Do |
|---|---|
| Add a barcode | Type it, or click the box and scan the label; choose what one scan adds (1 base unit, or 1 pack unit such as BOX = 12 PCS); optional note; **Add barcode** |
| Correct a wrong barcode | **Correct** on its row, fix the value or the unit, **Save** |
| Remove a barcode | **Remove**, then **Yes, remove ...** |

A cashier sees the list but cannot change it. Every change is in the audit log ("ProductBarcodeChanged", on the item).

## Rules (checked by the server)

| Rule | Why |
|---|---|
| One barcode belongs to one item in the business (ignoring capitals and spaces around it) | one scan must find one item |
| A barcode can never be the SKU of an item (the scanner also finds items by SKU) | same |
| Letters, digits and symbols only, up to 100; leading zeros kept | labels are printed this way |
| A pack barcode names one of the item's own units; that unit cannot be removed while a barcode uses it | the scan must add the right quantity |
| If the pack unit is switched off, the pack barcode finds nothing (the cashier looks the item up) | never add 1 PCS for a BOX label |
| At most 20 barcodes per item | |

## At the counter

- Scanning a pack barcode adds **1 BOX** (12 PCS leave stock; the bill line shows BOX). Scanning it again adds one
  more BOX. A pack is refused when less than one whole pack is in stock.
- A scan never mixes units on one line: if the item is already in the bill in PCS, its BOX label is refused (and
  the other way round) with the unit of the line; change the quantity on that line.
- Picking an item from the item search works as before (base unit; the unit can be changed on the line).

## What does not change

The item, its SKU, prices and stock; every saved bill (bills keep their own item details, not the barcode); the
catalog import (it still refuses a barcode already in use). The catalog export's barcode column lists the barcodes
that scan as 1 base unit; pack barcodes are on the Barcodes panel. Physical scanner qualification stays a separate
customer-device item (G-08).

## Evidence

`backend/BoutiquePOS.Tests/W7_4_VariantBarcodes_Tests.cs` (roles, barcode text, add / duplicate / SKU conflict /
unit / correct / remove, scan, a sale of 1 BOX and its stock, saved bill unchanged, audit, other business),
`frontend/.../VariantBarcodesPanel.test.tsx`, `scannerService.test.ts` (pack scan, stock for a pack, no unit mixing).
Migration `20261228010000_W7_4_BarcodeUnit` (one nullable column; existing barcodes unchanged).
