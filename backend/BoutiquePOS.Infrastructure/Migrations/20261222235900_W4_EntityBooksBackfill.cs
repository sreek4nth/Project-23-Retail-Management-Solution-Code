using BoutiquePOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoutiquePOS.Infrastructure.Migrations
{
    /// <summary>
    /// W4 slice 1: fills ShopId and LegalEntityId on existing customer/supplier money records (data only;
    /// the columns come from migration W4_EntityBooks). Same rules as FinanceBooks for new records: the
    /// sale's shop, the collection's or payment's shift shop, the shop that received the bill's goods,
    /// else the main shop (first active shop by code). Groups without shops are left empty.
    /// Down does nothing: the columns are dropped by W4_EntityBooks Down.
    /// </summary>
    [DbContext(typeof(BoutiqueDbContext))]
    [Migration("20261222235900_W4_EntityBooksBackfill")]
    public partial class W4_EntityBooksBackfill : Migration
    {
        private const string Main = @"
            CREATE TEMP TABLE w4_main ON COMMIT DROP AS
            SELECT DISTINCT ON (""TenantId"") ""TenantId"", ""Id"" AS ""ShopId""
            FROM shops WHERE ""IsActive"" ORDER BY ""TenantId"", ""Code"", ""Id"";";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Main);

            // Collections and supplier payments: the shift's shop, else the main shop.
            migrationBuilder.Sql(@"
                UPDATE customer_collections c SET ""ShopId"" = s.""ShopId""
                FROM shifts s WHERE c.""ShopId"" IS NULL AND c.""ShiftId"" = s.""Id"" AND s.""ShopId"" IS NOT NULL;
                UPDATE customer_collections c SET ""ShopId"" = m.""ShopId""
                FROM w4_main m WHERE c.""ShopId"" IS NULL AND c.""TenantId"" = m.""TenantId"";
                UPDATE supplier_payments p SET ""ShopId"" = s.""ShopId""
                FROM shifts s WHERE p.""ShopId"" IS NULL AND p.""ShiftId"" = s.""Id"" AND s.""ShopId"" IS NOT NULL;
                UPDATE supplier_payments p SET ""ShopId"" = m.""ShopId""
                FROM w4_main m WHERE p.""ShopId"" IS NULL AND p.""TenantId"" = m.""TenantId"";");

            // Customer ledger: sale and void rows from the sale; collection rows from the collection;
            // opening rows and the rest from the main shop; an opening reversal follows its opening row.
            migrationBuilder.Sql(@"
                UPDATE customer_ledgers l SET ""ShopId"" = s.""ShopId""
                FROM sales s WHERE l.""ShopId"" IS NULL AND l.""ReferenceType"" IN ('Sale', 'SaleVoid')
                  AND l.""ReferenceId"" = s.""Id"" AND s.""ShopId"" IS NOT NULL;
                UPDATE customer_ledgers l SET ""ShopId"" = c.""ShopId""
                FROM customer_collections c WHERE l.""ShopId"" IS NULL AND l.""ReferenceType"" IN ('Collection', 'CollectionReversal')
                  AND l.""ReferenceId"" = c.""Id"" AND c.""ShopId"" IS NOT NULL;
                UPDATE customer_ledgers l SET ""ShopId"" = m.""ShopId""
                FROM w4_main m WHERE l.""ShopId"" IS NULL AND l.""ReferenceType"" <> 'OpeningBalanceReversal' AND l.""TenantId"" = m.""TenantId"";
                UPDATE customer_ledgers l SET ""ShopId"" = o.""ShopId""
                FROM customer_ledgers o WHERE l.""ShopId"" IS NULL AND l.""ReferenceType"" = 'OpeningBalanceReversal'
                  AND l.""ReferenceId"" = o.""Id"" AND o.""ShopId"" IS NOT NULL;
                UPDATE customer_ledgers l SET ""ShopId"" = m.""ShopId""
                FROM w4_main m WHERE l.""ShopId"" IS NULL AND l.""TenantId"" = m.""TenantId"";");

            // Supplier ledger: payment rows from the payment; bill rows from the receipt's shop; cash
            // discounts from their bill; purchase returns from their receipt or bill; else the main shop.
            migrationBuilder.Sql(@"
                CREATE TEMP TABLE w4_bill_shop ON COMMIT DROP AS
                SELECT DISTINCT ON (b.""Id"") b.""Id"" AS ""BillId"", g.""ReceivingShopId"" AS ""ShopId""
                FROM supplier_bills b JOIN goods_receipts g ON g.""PurchaseOrderId"" = b.""PurchaseOrderId""
                WHERE g.""ReceivingShopId"" IS NOT NULL ORDER BY b.""Id"", g.""CreatedAt"";
                UPDATE supplier_ledgers l SET ""ShopId"" = p.""ShopId""
                FROM supplier_payments p WHERE l.""ShopId"" IS NULL AND l.""MovementType"" = 'PaymentPosted' AND l.""ReferenceId"" = p.""Id"";
                UPDATE supplier_ledgers l SET ""ShopId"" = bs.""ShopId""
                FROM w4_bill_shop bs WHERE l.""ShopId"" IS NULL AND l.""MovementType"" = 'BillPosted' AND l.""ReferenceId"" = bs.""BillId"";
                UPDATE supplier_ledgers l SET ""ShopId"" = bs.""ShopId""
                FROM supplier_cash_discounts d JOIN w4_bill_shop bs ON bs.""BillId"" = d.""SupplierBillId""
                WHERE l.""ShopId"" IS NULL AND l.""MovementType"" IN ('CashDiscount', 'CashDiscountReversal') AND l.""ReferenceId"" = d.""Id"";
                UPDATE supplier_ledgers l SET ""ShopId"" = g.""ReceivingShopId""
                FROM purchase_returns r JOIN goods_receipts g ON g.""Id"" = r.""GoodsReceiptId""
                WHERE l.""ShopId"" IS NULL AND l.""MovementType"" = 'PurchaseReturnCredit' AND l.""ReferenceId"" = r.""Id"" AND g.""ReceivingShopId"" IS NOT NULL;
                UPDATE supplier_ledgers l SET ""ShopId"" = bs.""ShopId""
                FROM purchase_returns r JOIN w4_bill_shop bs ON bs.""BillId"" = r.""SupplierBillId""
                WHERE l.""ShopId"" IS NULL AND l.""MovementType"" = 'PurchaseReturnCredit' AND l.""ReferenceId"" = r.""Id"";
                UPDATE supplier_ledgers l SET ""ShopId"" = m.""ShopId""
                FROM w4_main m WHERE l.""ShopId"" IS NULL AND l.""TenantId"" = m.""TenantId"";");

            // Legal entity = the shop's entity, everywhere.
            foreach (var table in new[] { "customer_collections", "supplier_payments", "customer_ledgers", "supplier_ledgers" })
                migrationBuilder.Sql($@"
                    UPDATE {table} t SET ""LegalEntityId"" = s.""LegalEntityId""
                    FROM shops s WHERE t.""ShopId"" = s.""Id"" AND t.""LegalEntityId"" IS NULL;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
