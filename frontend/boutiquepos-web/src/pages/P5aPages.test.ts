// P5a (productization): the everyday pages use the shared page head (ui-page, ui-title) of the design package's
// style, rebuilt here. A static check on the page sources, so a later edit does not bring back a boxed header,
// a centred narrow page or emoji in a title.
import { describe, it, expect } from 'vitest';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const pages = [
  'catalog/CategoriesPage.tsx',
  'catalog/BrandsPage.tsx',
  'catalog/ProductsPage.tsx',
  'catalog/ProductVariantsPage.tsx',
  'commission/PaintersPage.tsx',
  'customers/CustomerDetailPage.tsx',
  'customers/CustomersPage.tsx',
  'inventory/CurrentStockPage.tsx',
  'inventory/DamagedStockPage.tsx',
  'inventory/InventoryDashboardPage.tsx',
  'inventory/InventoryLedgerPage.tsx',
  'inventory/InventoryValuationPage.tsx',
  'inventory/LowStockPage.tsx',
  'inventory/StockAdjustmentPage.tsx',
  'inventory/StockEntryPage.tsx',
  'reconciliation/DailyReconciliationPage.tsx',
  'reconciliation/DayBookPage.tsx',
  'returns/ProcessExchangePage.tsx',
  'returns/ProcessReturnPage.tsx',
  'returns/ReturnDetailPage.tsx',
  'returns/ReturnHistoryPage.tsx',
  'returns/ReturnsDashboardPage.tsx',
  'shifts/MyShiftPage.tsx',
  'stock/MinimumStockPage.tsx',
  'stock/StockByPlacePage.tsx',
  'stock/StockCountsPage.tsx',
  'suppliers/SupplierDetailPage.tsx',
  'suppliers/SuppliersPage.tsx',
];

describe('P5a page heads', () => {
  for (const p of pages) {
    it(p, () => {
      const src = readFileSync(join(__dirname, p), 'utf8');
      expect(src).toMatch(/className="ui-page|className="rms-page/);
      expect(src).toContain('ui-title');
      expect(src).not.toMatch(/maxWidth: '\d+px', margin: '0 auto'/);
      expect(src).not.toContain('👥');
    });
  }
});
