import { useState, useEffect, useRef } from 'react';
import ProductSearchPanel from '../../components/billing/ProductSearchPanel';
import BillingCartPanel from '../../components/billing/BillingCartPanel';
import DiscountControls from '../../components/billing/DiscountControls';
import GstSummaryPanel from '../../components/billing/GstSummaryPanel';
import PaymentCapturePanel from '../../components/billing/PaymentCapturePanel';
import InvoiceView from '../../components/billing/InvoiceView';
import { CustomerSearchWidget } from '../../components/customers/CustomerSearchWidget';
import { CustomerForm } from '../../components/customers/CustomerForm';
import { customerService } from '../../services/customer/customerService';
import { calculateSale } from '../../services/billing/saleCalculator';
import { getReconciliationError, getCreditSaleError } from '../../services/billing/paymentValidator';
import { checkCreditSale } from '../../services/billing/creditSaleCheck';
import { upiQrService } from '../../services/payments/upiQrService';
import PainterPicker from '../../components/commission/PainterPicker';
import { commissionService } from '../../services/commission/commissionService';
import { UncertainResult } from '../../services/operations/operationKey';
import { creditLimitService } from '../../services/customer/creditLimitService';
import type { CreditCheckResult } from '../../types/creditLimit';
import { useAuth } from '../../auth/useAuth';
import { useShop } from '../../shop/ShopContext';
import { validateCartForCheckout } from '../../services/billing/cartValidator';
import { salesService } from '../../services/billing/salesService';
import { scanToCart, scanUnitOf, scanUnitRefusal } from '../../services/billing/scannerService';
import ManagerApprovalDialog from '../../components/billing/ManagerApprovalDialog';
import CreditOverLimitApproval from '../../components/billing/CreditOverLimitApproval';
import ShiftStatusBanner from '../../components/shifts/ShiftStatusBanner';
import { CASHIER_DISCOUNT_PCT_LIMIT } from '../../services/billing/discountThreshold';
import { effectiveUnitPrice, listUnitPrice } from '../../services/billing/priceOverride';
import { variantRateService } from '../../services/catalog/variantRateService';
import { settingsService } from '../../services/settings/settingsService';
import apiClient from '../../api/apiClient';
import type {
  SellableProductSearchResult,
  CartItem,
  DiscountType,
  PaymentSplitEntry,
  InvoicePreview,
} from '../../types/billing';
import type { Customer, CustomerFormData } from '../../types/customer';

import ScannerInput from '../../components/billing/ScannerInput';
import { useNavigate } from 'react-router-dom';
import Icon from '../../components/ui/Icon';
import ShortcutBar from '../../components/counter/ShortcutBar';
import CounterTenderDialog from '../../components/counter/CounterTenderDialog';
import PreviousBillsDialog from '../../components/counter/PreviousBillsDialog';
import CounterKeysDialog from '../../components/counter/CounterKeysDialog';
import CounterDialog from '../../components/counter/CounterDialog';
import CounterBillHeader, { type LastSavedBill } from '../../components/counter/CounterBillHeader';
import { invoiceNumberService } from '../../services/billing/invoiceNumberService';
import { loadCounterKeys, useCounterKeys, type CounterAction, type CounterKeyMap } from '../../services/billing/counterKeys';
import { tenderSummary } from '../../services/billing/tenderSummary';
import { timed } from '../../services/operations/perfLog';
import { devicesService } from '../../services/devices/devicesService';
import { fromDevice, type ScannerProfile } from '../../services/billing/scannerProfile';
import { listCounterBills, recordCounterBill, type CounterBill } from '../../services/billing/counterBills';
import PendingSaleNotice, { type PendingSaleKind } from '../../components/billing/PendingSaleNotice';
import { checkPendingSale, pendingSaleText, UNCERTAIN_SALE_TEXT } from '../../services/billing/pendingSale';
import type { ScannerInputHandle, ScanResult } from '../../components/billing/ScannerInput';
import type { ProductSearchPanelHandle } from '../../components/billing/ProductSearchPanel';
import { useKeyboardShortcuts, type ShortcutMap } from '../../hooks/useKeyboardShortcuts';
import { productSearchService } from '../../services/billing/productSearchService';
import type { VariantUnit } from '../../types/units';
import { clearEstimateHandoff, openLines, peekEstimate, toCartItem } from '../../services/estimates/estimateToBill';

export default function POSBillingPage({ counterMode = false }: { counterMode?: boolean } = {}) {
  const [cartItems, setCartItems] = useState<CartItem[]>([]);
  // W5.1-0b (F-69): the cart lines as they will be after the scans already made (updated at once by each scan,
  // and set again from the state after every render).
  const cartRef = useRef<CartItem[]>([]);
  useEffect(() => { cartRef.current = cartItems; }, [cartItems]);
  const [invoiceDiscountType, setInvoiceDiscountType] = useState<DiscountType | undefined>();
  const [invoiceDiscountValue, setInvoiceDiscountValue] = useState<number | undefined>();
  const [paymentSplits, setPaymentSplits] = useState<PaymentSplitEntry[]>([]);
  const [invoice, setInvoice] = useState<InvoicePreview | null>(null);
  // W5 slice 1: the painter who brought this bill (optional); linked right after the bill is posted.
  const [painter, setPainter] = useState<{ id: string; name: string }>({ id: '', name: '' });
  const [painterNotice, setPainterNotice] = useState<{ ok: boolean; text: string } | null>(null);
  const [completing, setCompleting] = useState(false);
  // W5.1-0b (F-68): set at once (not on the next render), so a second press in the same moment is stopped.
  const sendingRef = useRef(false);
  const invoiceRef = useRef(false);
  const [completeError, setCompleteError] = useState<string | null>(null);
  // W4 slice 7: over-limit credit needs a second owner/manager; the discount approval used on the try is kept.
  const [overLimit, setOverLimit] = useState<{ managerApprovalTokenId?: string } | null>(null);
  // C4 P0-6: re-check the shift banner after the server refuses cash for no open shift.
  const [shiftCheck, setShiftCheck] = useState(0);
  // C3: shown when the server rejects the sale because the bill total changed.
  const [repriceMessage, setRepriceMessage] = useState<string | null>(null);
  const [holding, setHolding] = useState(false);
  const [resuming, setResuming] = useState(false);
  const [selectedCustomer, setSelectedCustomer] = useState<Customer | null>(null);
  // C4 final run, G-02: owner/manager credit sale. Off by default; only offered when
  // a customer is selected; the server re-checks role, customer, limit and exposure.
  const { user } = useAuth();
  const canSellOnCredit =
    user?.role === 'BoutiqueOwner' || user?.role === 'StoreManager' || user?.role === 'SuperAdmin';
  const [sellOnCredit, setSellOnCredit] = useState(false);
  const [creditInfo, setCreditInfo] = useState<CreditCheckResult | null>(null);
  // Tracks which draft (if any) the current cart was resumed from. Cleared after a successful post.
  const [resumedDraftId, setResumedDraftId] = useState<string | null>(null);
  // C2 (Item 1): revision of the draft the current cart was resumed from.
  // Sent as expectedRevision on subsequent saves so the backend can reject stale writes.
  const [resumedDraftRevision, setResumedDraftRevision] = useState<number | null>(null);
  // C2 (Item 1): warnings produced by /api/Drafts/{id}/validate on resume.
  // Complete Sale is disabled while draftIsValid is false.
  const [draftWarnings, setDraftWarnings] = useState<string[]>([]);
  const [draftIsValid, setDraftIsValid] = useState<boolean>(true);
  // C2 (Item 1): multi-draft picker.
  const [draftPickerOpen, setDraftPickerOpen] = useState(false);
  // C2 (Item 2): pending checkout resolution state.
  const [pendingOperationMessage, setPendingOperationMessage] = useState<string | null>(null);
  const [pendingOperationBlocksSale, setPendingOperationBlocksSale] = useState(false);
  // W5.1-0d (F-73): what is known about the bill whose answer was lost, and its operation ID.
  const [pendingKind, setPendingKind] = useState<PendingSaleKind>('uncertain');
  const [pendingKey, setPendingKey] = useState<string | null>(null);
  const [pendingChecking, setPendingChecking] = useState(false);
  const [availableDrafts, setAvailableDrafts] = useState<any[]>([]);

  // C3 DEC-05: refs for F2 (search focus) and F4 (scanner focus).
  const scannerRef = useRef<ScannerInputHandle>(null);
  const searchPanelRef = useRef<ProductSearchPanelHandle>(null);
  // P5d: at the counter the item search is a window (F2), as in the design package; it stays mounted while hidden,
  // so an unknown scan can still put its code in the search without moving the focus out of the scan box.
  const [findOpen, setFindOpen] = useState(false);
  const [customerOpen, setCustomerOpen] = useState(false); // P5d: Find a customer window at the counter
  // ENH-03 / REQ-01: add a new customer from the Find a customer window; null = searching.
  const [newCustomer, setNewCustomer] = useState<Partial<CustomerFormData> | null>(null);
  const [newCustomerSaving, setNewCustomerSaving] = useState(false);
  const [newCustomerError, setNewCustomerError] = useState('');
  const [customerTerm, setCustomerTerm] = useState(''); // what is typed in the Find a customer window
  // ENH-16 / REQ-08: the number the next bill would get (read only) and the last bill saved at this counter.
  const [nextInvoiceNumber, setNextInvoiceNumber] = useState<string | null>(null);
  const [lastSavedBill, setLastSavedBill] = useState<LastSavedBill | null>(null);
  const refreshNextInvoiceNumber = () => {
    if (!counterMode) return;
    invoiceNumberService.next().then(setNextInvoiceNumber).catch(() => setNextInvoiceNumber(null));
  };
  useEffect(() => { refreshNextInvoiceNumber(); }, []); // eslint-disable-line react-hooks/exhaustive-deps
  // W5.1-1: full-screen counter (route /counter). Same bill, same checks; only the layout and the keys differ.
  const navigate = useNavigate();
  const customerBoxRef = useRef<HTMLDivElement>(null);
  const [counterKeys, setCounterKeys] = useState<CounterKeyMap>(() => loadCounterKeys());
  const [tenderOpen, setTenderOpen] = useState(false);
  const [previousOpen, setPreviousOpen] = useState(false);
  const [keysOpen, setKeysOpen] = useState(false);
  const [confirmClearOpen, setConfirmClearOpen] = useState(false);
  const [counterBills, setCounterBills] = useState<CounterBill[]>(() => listCounterBills());
  const [counterNote, setCounterNote] = useState<string | null>(null);
  // W5.1-2a (HW-02): the scanner profile of this counter (none = today's behaviour).
  const [scannerProfile, setScannerProfile] = useState<ScannerProfile | null>(null);
  useEffect(() => {
    let stale = false;
    devicesService.myCounter()
      .then((r) => { if (!stale) setScannerProfile(fromDevice(r.data?.scanner)); })
      .catch(() => { if (!stale) setScannerProfile(null); });
    return () => { stale = true; };
  }, []);

  // C3 DEC-06: manager approval gate for discounts over 10%.
  // Set when a threshold check fails; the dialog captures approval before the
  // sale is submitted. In item 8 the dialog will verify a manager PIN; today it
  // records an acknowledgement so the flow is testable end to end.
  const [pendingApproval, setPendingApproval] = useState<{ reason: string; proceed: (tokenId: string) => void; cartPayload: { items: { productVariantId: string; quantity: number; lineDiscountType?: "Percentage" | "Fixed"; lineDiscountValue?: number; overrideUnitPrice?: number }[]; invoiceDiscountType?: "Percentage" | "Fixed"; invoiceDiscountValue?: number; acknowledgedGrandTotal: number } } | null>(null);

  // W1 slice 7c (NR-06): selling rates on bill lines. Owner/Manager may always choose a rate;
  // a cashier only when the company setting allows it (default OFF). The server checks this again
  // and takes the price from the rate itself.
  const [rateNames, setRateNames] = useState<string[]>(['Rate 1', 'Rate 2', 'Rate 3', 'Rate 4', 'Rate 5']);
  const [cashierMayChooseRate, setCashierMayChooseRate] = useState(false);
  const isManagerOrOwner = user?.role === 'BoutiqueOwner' || user?.role === 'StoreManager' || user?.role === 'SuperAdmin';
  const canChooseRate = isManagerOrOwner || cashierMayChooseRate;

  // W2 slice 6b (NR-09): lines sent from an estimate are loaded once into an empty bill. Each item
  // is found again by SKU for its stock; a missing item is reported, not added.
  const [estimateNote, setEstimateNote] = useState<string | null>(null);
  useEffect(() => {
    // Removed only after loading (React StrictMode runs this effect twice in development).
    const handoff = peekEstimate();
    if (!handoff) return;
    let cancelled = false;
    void (async () => {
      const items: CartItem[] = [];
      const missing: string[] = [];
      for (const line of openLines(handoff.lines)) {
        try {
          const { data } = await productSearchService.findByCode(line.sku);
          const stock = data.find((d) => d.productVariantId === line.productVariantId);
          if (stock) items.push(toCartItem(line, handoff.estimateNumber, stock));
          else missing.push(line.sku);
        } catch {
          missing.push(line.sku);
        }
      }
      if (cancelled) return;
      clearEstimateHandoff();
      setCartItems(items);
      setEstimateNote(`Billing ${items.length} line(s) of estimate ${handoff.estimateNumber}.`
        + (missing.length > 0 ? ` Not found for sale: ${missing.join(', ')}.` : ''));
    })();
    return () => { cancelled = true; };
  }, []);

  useEffect(() => {
    settingsService.getEffective({ id: 'company', label: 'Company', level: 'Group', scopeId: '' })
      .then(({ data }) => {
        setCashierMayChooseRate(data.find((s) => s.key === 'billing.cashier_can_choose_rate')?.value === 'true');
        setRateNames([1, 2, 3, 4, 5].map((slot) =>
          data.find((s) => s.key === `catalog.rate_name_${slot}`)?.value?.trim() || `Rate ${slot}`));
      })
      .catch(() => {}); // no rate choice for a cashier; Owner/Manager still see default names
  }, []);

  // W4 slice 5: the approved UPI payee of the current shop (empty = not shown).
  // W5 slice 0 (W4 review 5.4): with the shop's bank-issued QR picture, only when it was set for this UPI ID.
  const [upiPayee, setUpiPayee] = useState<{ vpa: string; name: string; qrDataUrl?: string | null } | null>(null);
  const { currentShop: payeeShop } = useShop();
  useEffect(() => {
    if (!payeeShop?.shopId) { setUpiPayee(null); return; }
    let stale = false;
    upiQrService.get(payeeShop.shopId)
      .then((qr) => {
        if (stale) return;
        const vpa = qr.currentVpa?.trim() ?? '';
        setUpiPayee(vpa ? { vpa, name: qr.currentName?.trim() ?? '', qrDataUrl: qr.matchesCurrent ? qr.imageDataUrl : null } : null);
      })
      .catch(() => { if (!stale) setUpiPayee(null); });
    return () => { stale = true; };
  }, [payeeShop?.shopId]);

  // Loads the item's rates (those with a price) once it is in the cart.
  const loadRates = async (productId: string, productVariantId: string) => {
    try {
      const { data } = await variantRateService.getAll(productId, productVariantId);
      const rates = data.filter((r) => r.price !== null && r.price > 0).map((r) => ({ slot: r.slot, price: r.price as number }));
      setCartItems((prev) => prev.map((c) => (c.productVariantId === productVariantId ? { ...c, rates } : c)));
    } catch {
      // no rate list for this line: it stays at the selling price
    }
  };

  // Choosing a rate (or the selling price) clears a manual price on that line.
  const handleUpdateRate = (productVariantId: string, slot: number | undefined) => {
    setCartItems((prev) => prev.map((c) => {
      if (c.productVariantId !== productVariantId) return c;
      const rate = c.rates?.find((r) => r.slot === slot);
      return {
        ...c,
        rateSlot: rate?.slot,
        rateUnitPrice: rate?.price,
        rateName: rate ? rateNames[rate.slot - 1] : undefined,
        overrideUnitPrice: undefined,
      };
    }));
  };

  const handleSelect = (item: SellableProductSearchResult, scanned = false): boolean | string => {
    // W7-4 (GAP-W7-003): a scanned barcode can sell in one of the item's units (1 BOX = 12 PCS). A scan never
    // mixes units on one line: scanning the pack barcode of an item billed in another unit (or the other way
    // round) is not added, and the cashier is told which unit the line is in. Picking from the item search
    // works as before (base unit; the line's unit can be changed on the line).
    const scanUnit = scanned ? scanUnitOf(item) : null;
    if (scanned) {
      const refusal = scanUnitRefusal(cartRef.current.find((c) => c.productVariantId === item.productVariantId), item.sku, scanUnit);
      if (refusal) return refusal;
    }
    if (canChooseRate && !cartItems.some((c) => c.productVariantId === item.productVariantId)) {
      void loadRates(item.productId, item.productVariantId);
    }
    // W5.1-0b (F-69): tell the scanner whether the line could grow. cartRef holds the lines including scans
    // made since the last render, so quick repeated scans are judged on the real count.
    const before = cartRef.current.find((c) => c.productVariantId === item.productVariantId);
    let added = true;
    if (before) {
      if (before.estimateLineId) added = false;
      else if (before.unitId && before.unitFactor) added = ((before.enteredQuantity ?? 1) + 1) * before.unitFactor <= before.quantityAvailable;
      else added = before.quantity + 1 <= before.quantityAvailable;
    }
    const grow = (prev: CartItem[]): CartItem[] => {
      const existing = prev.find((c) => c.productVariantId === item.productVariantId);
      if (existing) {
        return prev.map((c) => {
          if (c.productVariantId !== item.productVariantId) return c;
          if (c.estimateLineId) return c; // W2 slice 6b: estimate lines keep the estimate's quantity
          // W2 slice 4a: a line in another unit grows by one of that unit.
          if (c.unitId && c.unitFactor) {
            const entered = (c.enteredQuantity ?? 1) + 1;
            const base = entered * c.unitFactor;
            return base <= c.quantityAvailable ? { ...c, enteredQuantity: entered, quantity: Number(base.toFixed(6)) } : c;
          }
          return { ...c, quantity: Math.min(c.quantity + 1, c.quantityAvailable) };
        });
      }
      return [
        ...prev,
        {
          productVariantId: item.productVariantId,
          productId: item.productId,
          productName: item.productName,
          sku: item.sku,
          size: item.size,
          color: item.color,
          sellingPrice: item.sellingPrice,
          gstRate: item.gstRate,
          quantityAvailable: item.quantityAvailable,
          quantity: scanUnit ? Number(scanUnit.factor.toFixed(6)) : 1,
          isTaxInclusive: item.isTaxInclusive,
          ...(scanUnit ? { unitId: scanUnit.unitId, unitCode: scanUnit.code, unitFactor: scanUnit.factor, enteredQuantity: 1 } : {}),
        },
      ];
    };
    cartRef.current = grow(cartRef.current);
    setCartItems(grow);
    return added;
  };

  const handleUpdateQuantity = (productVariantId: string, quantity: number) => {
    setCartItems((prev) => prev.map((c) => (c.productVariantId === productVariantId ? { ...c, quantity } : c)));
  };

  // W2 slice 4a (GAP-W1-026): sell a line in one of the item's units. The quantity box then counts
  // that unit; quantity stays the base quantity (units x factor). The server converts again and
  // refuses a mismatch. null = back to the base unit (1).
  const handleUpdateUnit = (productVariantId: string, unit: VariantUnit | null, enteredQuantity?: number) => {
    setCartItems((prev) => prev.map((c) => {
      if (c.productVariantId !== productVariantId) return c;
      if (!unit) {
        return { ...c, unitId: undefined, unitCode: undefined, unitFactor: undefined, enteredQuantity: undefined, quantity: 1 };
      }
      const entered = enteredQuantity ?? 1;
      return {
        ...c,
        unitId: unit.unitId,
        unitCode: unit.code,
        unitFactor: unit.factor,
        enteredQuantity: entered,
        quantity: Number((entered * unit.factor).toFixed(6)),
      };
    }));
  };

  const handleRemove = (productVariantId: string) => {
    setCartItems((prev) => prev.filter((c) => c.productVariantId !== productVariantId));
  };

  // C4 P0-5: manual selling price on a line (undefined clears it).
  const handleUpdatePrice = (productVariantId: string, price: number | undefined) => {
    setCartItems((prev) =>
      prev.map((c) => (c.productVariantId === productVariantId ? { ...c, overrideUnitPrice: price } : c))
    );
  };

  const handleUpdateLineDiscount = (productVariantId: string, type?: DiscountType, value?: number) => {
    setCartItems((prev) =>
      prev.map((c) =>
        c.productVariantId === productVariantId
          ? { ...c, lineDiscountType: type, lineDiscountValue: value }
          : c
      )
    );
  };

  const calc = calculateSale(
    cartItems.map((i) => ({
      productVariantId: i.productVariantId,
      quantity: i.quantity,
      unitPrice: effectiveUnitPrice(i),
      gstRate: i.gstRate,
      taxInclusive: i.isTaxInclusive,
      lineDiscountType: i.lineDiscountType,
      lineDiscountValue: i.lineDiscountValue,
    })),
    invoiceDiscountType,
    invoiceDiscountValue
  );

  // C4 final run, G-02: in credit mode the payment check is the credit-sale rule,
  // plus customer/limit checks against the latest read of the customer's credit.
  // W4 slice 9a (manual check, F-01): credit above the available credit is not a screen error (see creditSaleCheck).
  const tenderedTotal = Math.round(paymentSplits.reduce((s, p) => s + p.amount, 0) * 100) / 100;
  const { error: creditError, overLimit: creditOverLimit, creditPortion } =
    checkCreditSale(sellOnCredit, !!selectedCustomer, creditInfo, calc.grandTotal, paymentSplits);
  const reconciliationError = sellOnCredit ? creditError : getReconciliationError(calc.grandTotal, paymentSplits);
  const cartError = validateCartForCheckout(cartItems);
  // W5.1-0b (F-68): nothing is sent while the saved bill is still on screen (its lines stay behind the window).
  const completeBlocked = cartItems.length === 0 || !!reconciliationError || !!cartError || completing || !draftIsValid || pendingOperationBlocksSale || !!invoice;

    // W1 slice 4f: the shop cannot be changed while a bill is open or its result is unknown.
  const { setBillOpen } = useShop();
  const billOpen = cartItems.length > 0 || pendingOperationBlocksSale;
  useEffect(() => {
    setBillOpen(billOpen);
    return () => setBillOpen(false);
  }, [billOpen, setBillOpen]);
  
  // C4 final run, G-02: read the selected customer's credit (limit / exposure /
  // available) for owners and managers; turn credit mode off when the customer changes.
  useEffect(() => {
    setSellOnCredit(false);
    setCreditInfo(null);
    if (!selectedCustomer || !canSellOnCredit) return;
    let cancelled = false;
    creditLimitService.check(selectedCustomer.id, 0)
      .then((r) => { if (!cancelled && r && typeof r === 'object' && 'creditEnabled' in r) setCreditInfo(r); })
      .catch(() => { if (!cancelled) setCreditInfo(null); });
    return () => { cancelled = true; };
  }, [selectedCustomer?.id, canSellOnCredit]);

  // W5.1-0d (F-73): ask the server what became of the bill whose answer was lost, by its operation ID, and
  // allow only what is safe: a saved bill is shown by number and never sent again; a bill the server has no
  // record of may be sent again with the SAME ID (the server saves one bill per ID); anything else stays blocked.
  const checkPendingOperation = async () => {
    const key = salesService.getPendingOperationKey();
    if (!key) { setPendingOperationMessage(null); setPendingOperationBlocksSale(false); setPendingKey(null); return; }
    setPendingKey(key);
    setPendingChecking(true);
    const state = await checkPendingSale(key);
    setPendingChecking(false);
    setPendingKind(state.kind);
    setPendingOperationMessage(pendingSaleText(state));
    if (state.kind === 'saved') {
      salesService.clearPendingOperation(); // the bill is saved: this ID is done
      invoiceRef.current = true;            // nothing more is sent for it; "Start next bill" resets
      setPendingOperationBlocksSale(true);
    } else if (state.kind === 'not_saved') {
      setPendingOperationBlocksSale(false); // Complete Sale resends with the same ID (kept in sessionStorage)
    } else {
      setPendingOperationBlocksSale(true);
    }
  };

  // C2 (Item 2): on mount, check for a pending checkout from a previous session.
  useEffect(() => {
    if (!salesService.getPendingOperationKey()) return;
    void checkPendingOperation();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const startNextAfterSavedPending = () => {
    setPendingOperationMessage(null);
    setPendingOperationBlocksSale(false);
    setPendingKey(null);
    resetForNextSale();
  };

  const dismissPendingOperation = () => {
    const typed = window.prompt(
      'To clear this unresolved checkout, type RESOLVED after verifying in Sales history that no duplicate sale exists:'
    );
    if (typed !== 'RESOLVED') return;

    salesService.clearPendingOperation();
    setPendingOperationMessage(null);
    setPendingOperationBlocksSale(false);
    setPendingKey(null);
  };

  const resetForNextSale = () => {
    salesService.startNextBill(); // W5.1-0b (F-68): the next bill gets its own operation key
    refreshNextInvoiceNumber();   // ENH-16: the number the new bill would get now
    invoiceRef.current = false;
    setCartItems([]);
    setPainter({ id: '', name: '' });
    setEstimateNote(null);
    setInvoiceDiscountType(undefined);
    setInvoiceDiscountValue(undefined);
    setPaymentSplits([]);
    setSelectedCustomer(null);
    setResumedDraftId(null);
    setResumedDraftRevision(null);
    setDraftWarnings([]);
    setDraftIsValid(true);
    setDraftPickerOpen(false);
    setAvailableDrafts([]);
    setRepriceMessage(null);
  };

  // C3 DEC-05: scanner fast-path. Called by ScannerInput on Enter.
  const handleScan = async (barcode: string): Promise<ScanResult> => {
    // W5.1-1: at the counter a scan while the saved bill is still shown is not added (and not lost silently):
    // the cashier closes the saved bill first.
    if (counterMode && invoiceRef.current) {
      return { ok: false, message: 'Not added: the saved bill is still shown. Press Esc for the next bill, then scan again' };
    }
    // W5.1-3 (POS-18): scan-to-cart time as the cashier sees it (lookup and adding the line).
    const result = await timed('scanToCart', () => scanToCart(
      barcode,
      (b) => productSearchService.findByCode(b), // W2 slice 1: exact code only (GAP-W0-001)
      (item) => handleSelect(item, true) // W7-4: a pack barcode adds 1 of its unit
    ), (r) => r.ok);
    // W5.1-1 (Set 02 09: unknown barcode opens lookup without adding a line; manual search after a failure).
    // The code is put in the item search, but the focus stays in the scan box so the next scans are not typed
    // into the search; the cashier presses the search key to go there.
    if (counterMode && !result.ok && /No product matches|More than one product|Lookup failed/.test(result.message ?? '')) {
      searchPanelRef.current?.show(barcode.trim());
      return { ...result, message: `${result.message} - press ${counterKeys.search} to look it up` };
    }
    return result;
  };

  // C3 DEC-05: keyboard shortcut map. F2 -> search, F4 -> scanner, F9 -> complete.
  // Esc closes the topmost open UI; Ctrl+Backspace clears the cart (DEC-06 - no approval).
  // F8 and Ctrl+Z are deferred to items 7 and a follow-up respectively.
  const shortcuts: ShortcutMap = {
    F2: () => searchPanelRef.current?.focus(),
    F4: () => scannerRef.current?.focus(),
    F9: () => {
      if (!completeBlocked) handleCompleteSale();
    },
    Escape: () => {
      if (draftPickerOpen) { setDraftPickerOpen(false); return; }
      if (invoice) { setInvoice(null); resetForNextSale(); if (counterMode) backToScan(); return; }
    },
    "Ctrl+Backspace": () => {
      setCartItems([]);
    },
  };

  // W5.1-1: at the counter only Esc stays with the page keys; the other keys are the counter's own (below).
  useKeyboardShortcuts(counterMode ? { Escape: shortcuts.Escape } : shortcuts);

  // ENH-03: the typed search text becomes the mobile number when it looks like one, otherwise the name.
  const newCustomerPrefill = (term: string): Partial<CustomerFormData> =>
    /^[+\d][\d\s-]*$/.test(term) ? { mobileNumber: term.replace(/[\s-]/g, '') } : { name: term };
  const closeCustomerWindow = () => { setCustomerOpen(false); setNewCustomer(null); setNewCustomerError(''); setCustomerTerm(''); backToScan(); };
  const backToCustomerSearch = () => {
    setNewCustomer(null); setNewCustomerError(''); setCustomerTerm('');
    window.setTimeout(() => document.querySelector<HTMLInputElement>('.rms-customer-window input')?.focus(), 0);
  };
  const createCustomerAtCounter = async (data: CustomerFormData) => {
    setNewCustomerSaving(true); setNewCustomerError('');
    try {
      // Same server endpoint and checks as the Customers page (duplicate mobile refused there).
      const created = await customerService.create(data);
      const full = await customerService.getById(created.data.id).then((r) => r.data).catch(() => created.data);
      setSelectedCustomer(full);
      closeCustomerWindow();
    } catch (err: unknown) {
      const apiErr = (err as { response?: { data?: { error?: string } } })?.response?.data?.error;
      setNewCustomerError(apiErr ?? 'The customer could not be saved. Please try again.');
    } finally {
      setNewCustomerSaving(false);
    }
  };
  const counterDialogOpen = findOpen || customerOpen || tenderOpen || previousOpen || keysOpen || confirmClearOpen || draftPickerOpen
    || !!pendingApproval || !!overLimit || !!invoice;
  const backToScan = () => window.setTimeout(() => scannerRef.current?.focus(), 0);
  // P2: the same actions for the keys and for the buttons of the key bar.
  const counterActions: Record<CounterAction, () => void> = {
    help: () => setKeysOpen(true),
    search: () => { if (counterMode) { setFindOpen(true); window.setTimeout(() => searchPanelRef.current?.focus(), 0); } else searchPanelRef.current?.focus(); },
    previousBills: () => { setCounterBills(listCounterBills()); setPreviousOpen(true); },
    scan: () => scannerRef.current?.focus(),
    hold: () => { if (cartItems.length > 0 && !holding && !completing) void handleHoldDraft(); },
    recall: () => { if (!resuming) void handleResumeDraft(); },
    tender: () => { if (cartItems.length > 0) setTenderOpen(true); },
    complete: () => { if (!completeBlocked) handleCompleteSale(); },
    customer: () => { if (counterMode) { setCustomerOpen(true); window.setTimeout(() => document.querySelector<HTMLInputElement>('.rms-customer-window input')?.focus(), 0); } else customerBoxRef.current?.querySelector<HTMLInputElement>('input')?.focus(); },
    clearBill: () => { if (cartItems.length > 0) setConfirmClearOpen(true); },
  };
  useCounterKeys(counterKeys, counterActions, counterMode && !counterDialogOpen);

  // W5.1-1: the saved-bill window at the counter: P prints, Enter starts the next bill (Esc too, above).
  useEffect(() => {
    if (!counterMode || !invoice) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.ctrlKey || e.altKey || e.metaKey) return;
      if (e.key === 'p' || e.key === 'P') { e.preventDefault(); window.open(`/receipts/${invoice.saleId}/print`, '_blank'); }
      else if (e.key === 'Enter') { e.preventDefault(); setInvoice(null); resetForNextSale(); backToScan(); }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [counterMode, invoice]);

  const handleHoldDraft = async () => {
    if (cartItems.length === 0) return;
    setHolding(true);
    try {
      const payload = JSON.stringify({
        items: cartItems,
        invoiceDiscountType,
        invoiceDiscountValue,
        payments: paymentSplits,
      });
      const body: any = {
        customerId: selectedCustomer?.id,
        payloadJson: payload,
        referenceNote: `Held on ${new Date().toLocaleTimeString()}`
      };
      if (resumedDraftId) {
        body.draftId = resumedDraftId;
        if (resumedDraftRevision !== null) {
          body.expectedRevision = resumedDraftRevision;
        }
      }
      const res = await apiClient.post('/drafts', body);
      const savedId = res?.data?.draftId ?? res?.data?.id ?? resumedDraftId;
      if (savedId) {
        setResumedDraftId(savedId);
        if (resumedDraftRevision !== null) {
          setResumedDraftRevision(resumedDraftRevision + 1);
        }
      }
      alert(resumedDraftId ? 'Draft updated successfully!' : 'Draft held successfully!');
      resetForNextSale();
    } catch (err: any) {
      const msg = err?.response?.data?.error ?? err.message;
      if (err?.response?.status === 409 || /revision/i.test(String(msg))) {
        alert('This draft was changed in another tab. Please reload and try again. ' + msg);
      } else {
        alert('Failed to hold draft: ' + msg);
      }
    } finally {
      setHolding(false);
    }
  };


  const handleResumeDraft = async () => {
    setResuming(true);
    try {
      const res = await apiClient.get('/drafts');
      const drafts = res.data;
      if (!drafts || drafts.length === 0) {
        alert('No saved drafts found for this cashier.');
        return;
      }
      setAvailableDrafts(drafts);
      setDraftPickerOpen(true);
    } catch (err: any) {
      alert('Failed to load drafts: ' + (err?.response?.data?.error ?? err.message));
    } finally {
      setResuming(false);
    }
  };

  const handlePickDraft = async (draft: any) => {
    setResuming(true);
    try {
      const parsed = JSON.parse(draft.draftPayloadJson);
      setCartItems(parsed.items || []);
      setInvoiceDiscountType(parsed.invoiceDiscountType);
      setInvoiceDiscountValue(parsed.invoiceDiscountValue);
      setPaymentSplits(parsed.payments || []);
      setResumedDraftId(draft.id);
      setResumedDraftRevision(typeof draft.revision === 'number' ? draft.revision : null);
      if (draft.customerId) {
        try {
          const custRes = await apiClient.get(`/customers/${draft.customerId}`);
          setSelectedCustomer(custRes.data);
        } catch {
          setSelectedCustomer(null);
        }
      } else {
        setSelectedCustomer(null);
      }
      // C2 (Item 1): validate the draft against current catalogue + inventory
      // before letting the cashier complete the sale.
      try {
        const vres = await apiClient.get(`/drafts/${draft.id}/validate`);
        const validData = vres.data || {}
        setDraftIsValid(validData.isValid !== false);
        setDraftWarnings(Array.isArray(validData.warnings) ? validData.warnings : []);
      } catch {
        setDraftIsValid(false);
        setDraftWarnings(['Could not verify this draft against current prices/stock. Please retry or contact support.']);
      }
      setDraftPickerOpen(false);
      alert('Draft resumed successfully!');
    } catch (err: any) {
      alert('Failed to resume draft: ' + (err?.response?.data?.error ?? err.message));
    } finally {
      setResuming(false);
    }
  };

  // C3 DEC-06: returns the reason the sale requires manager approval, or null
  // if all discounts are within the cashier threshold. Percentage discounts on
  // both line items and the invoice are checked.
  const checkDiscountThreshold = (): string | null => {
    // C3 follow-up (reviewer 2026-11-09): use the backend-equivalent denominator.
    // Backend grossSubTotal = Σ(LineSubtotal) — the pure pre-discount subtotal.
    // calc.subTotal is post-discount/post-tax, so it must NOT be used here.
    const grossSubTotal = calc.lines.reduce((sum, l) => sum + l.lineSubtotal, 0);
    if (grossSubTotal <= 0) return null;
    const totalDiscount = calc.itemDiscountTotal + calc.invoiceDiscountAmount;
    const effectivePct = (totalDiscount / grossSubTotal) * 100;
    const reasons: string[] = [];
    if (effectivePct > CASHIER_DISCOUNT_PCT_LIMIT) {
      reasons.push(`Combined effective discount of ${effectivePct.toFixed(2)}% exceeds the ${CASHIER_DISCOUNT_PCT_LIMIT}% cashier limit.`);
    }
    // C4 P0-5 (DEC-06 #2): any manual price change needs manager approval.
    const overridden = cartItems.filter((c) => c.overrideUnitPrice !== undefined);
    if (overridden.length > 0) {
      reasons.push(
        `Price changed on ${overridden.length} item(s): ` +
          overridden.map((c) => `${c.sku} ₹${listUnitPrice(c).toFixed(2)} → ₹${c.overrideUnitPrice!.toFixed(2)}`).join(', ') + '.'
      );
    }
    return reasons.length > 0 ? `${reasons.join(' ')} Manager approval required.` : null;
  };

  // C3 DEC-06: entry point for the Complete Sale button and F9. Runs the
  // discount threshold check; if the sale needs manager approval, shows the
  // dialog and only proceeds when approved. Delegates the actual posting to
  // handleCompleteSaleApproved, which contains the original sale logic.
  const handleCompleteSale = async () => {
    if (cartItems.length === 0 || reconciliationError || cartError) return;

    const thresholdReason = checkDiscountThreshold();
    if (thresholdReason) {
      const cartPayloadForApproval = {
        items: cartItems.map((c) => ({
          productVariantId: c.productVariantId,
          quantity: c.quantity,
          lineDiscountType: c.lineDiscountType,
          lineDiscountValue: c.lineDiscountValue,
          overrideUnitPrice: c.overrideUnitPrice,
        })),
        invoiceDiscountType,
        invoiceDiscountValue,
        acknowledgedGrandTotal: calc.grandTotal,
      };
      setPendingApproval({
        reason: thresholdReason,
        cartPayload: cartPayloadForApproval,
        proceed: (tokenId) => {
          setPendingApproval(null);
          void handleCompleteSaleApproved(tokenId);
        },
      });
      return;
    }

    await handleCompleteSaleApproved();
  };

  const handleCompleteSaleApproved = async (managerApprovalTokenId?: string, creditApprovalTokenId?: string) => {
    if (cartItems.length === 0 || reconciliationError || cartError) return;
    // W5.1-0b (F-68): one send at a time, and none once this bill is saved (a second quick press, or F9 with
    // the "bill saved" window open, does not start another sale). The server key is the real guard.
    if (sendingRef.current || invoiceRef.current) return;
    sendingRef.current = true;
    setCompleting(true);
    setCompleteError(null);
    try {
      const res = await timed('posting', () => salesService.completeSale({
        customerId: selectedCustomer?.id,
        items: cartItems.map((c) => ({
          productVariantId: c.productVariantId,
          quantity: c.quantity,
          lineDiscountType: c.lineDiscountType,
          lineDiscountValue: c.lineDiscountValue,
          overrideUnitPrice: c.overrideUnitPrice,
          rateSlot: c.rateSlot, // W1 slice 7c: the server prices the line from this rate
          unitId: c.unitId, // W2 slice 4a: the server converts enteredQuantity of this unit
          enteredQuantity: c.unitId ? c.enteredQuantity : undefined,
          estimateLineId: c.estimateLineId, // W2 slice 6b: server checks and marks the estimate line
        })),
        invoiceDiscountType,
        invoiceDiscountValue,
        payments: paymentSplits.map((p) => ({
          paymentMode: p.paymentMode,
          amount: p.amount,
          referenceNumber: p.referenceNumber,
          cashReceived: p.cashReceived,
          cashApplied: p.cashApplied,
          changeGiven: p.changeGiven,
          operator: p.operator,
        })),
        // C3: send the total the cashier's screen currently displays. The server
        // rejects if its own recomputed total differs.
        acknowledgedGrandTotal: calc.grandTotal,
        managerApprovalTokenId,
        isCreditSale: sellOnCredit,
        creditApprovalTokenId,
      }));
      const data = res.data;

      // C2: If this cart was resumed from a draft, mark the draft as posted so it
      // cannot be reused. This is best-effort; a failure here does not roll back the
      // already-committed sale.
      if (resumedDraftId && data.saleId) {
        try {
          await apiClient.post(`/drafts/${resumedDraftId}/mark-posted`, { saleId: data.saleId });
        } catch {
          // Log to console, do not fail the sale
          console.warn('Could not mark draft as posted:', resumedDraftId);
        }
      }

      // W5 slice 1: link the painter to the posted bill (the bill itself is already saved).
      if (painter.id && data.saleId) {
        const named = painter.name;
        commissionService.link(data.saleId, painter.id)
          .then(() => setPainterNotice({ ok: true, text: `Bill ${data.invoiceNumber} linked to painter ${named}.` }))
          .catch((linkErr) => setPainterNotice({
            ok: false,
            text: linkErr instanceof UncertainResult
              ? `Not confirmed whether bill ${data.invoiceNumber} was linked to ${named}. Check Operation status (${linkErr.operationKey}).`
              : `Bill ${data.invoiceNumber} was saved, but the painter was not linked. An owner or manager can link it from the Painters screen.`,
          }));
      }

      invoiceRef.current = true; // W5.1-0b (F-68): this bill is saved; nothing more is sent for it
      setPendingOperationMessage(null); // W5.1-0d: a bill re-sent after "not saved" is now saved
      setPendingKey(null);
      setInvoice({
        saleId: data.saleId,
        invoiceNumber: data.invoiceNumber,
        invoiceDate: data.invoiceDate,
        customerName: data.customerName,
        items: data.items,
        subTotal: data.subTotal,
        itemDiscountTotal: data.itemDiscountTotal,
        invoiceDiscountAmount: data.invoiceDiscountAmount,
        taxableTotal: data.taxableTotal,
        gstTotal: data.gstTotal,
        grandTotal: data.grandTotal,
        payments: paymentSplits,
        creditAmount: sellOnCredit ? Math.round((data.grandTotal - tenderedTotal) * 100) / 100 : undefined,
      });
      setSellOnCredit(false);
      // W5.1-1 (POS-13): keep it in this counter's list of previous bills (this browser session only).
      if (data.invoiceNumber) setLastSavedBill({ invoiceNumber: data.invoiceNumber, at: new Date(), grandTotal: data.grandTotal }); // ENH-16
      if (data.saleId && data.invoiceNumber) {
        recordCounterBill({ saleId: data.saleId, invoiceNumber: data.invoiceNumber, grandTotal: data.grandTotal, at: new Date().toISOString() });
        setCounterBills(listCounterBills());
      }
    } catch (err: any) {
      const status = err?.response?.status;
      const isCertainFailure = status && status < 500;

      // C3: a reprice rejection is a safe, definite failure - the sale was not posted.
      // Show the reprice banner and do NOT fall through to the pending-operation path.
      const code = err?.response?.data?.code;
      // W2 slice 2a: shop/counter refusals are also definite (nothing was posted).
      if (code === 'no_open_shift' || code === 'shift_without_shop' || code === 'shop_access_denied') {
        // Definite failure: nothing was posted. Point the cashier at My Shift.
        setShiftCheck((n) => n + 1);
        setCompleteError(err?.response?.data?.error ?? 'Open your shift before taking cash.');
        return;
      }
      if (code === 'credit_limit_exceeded' || code === 'credit_approval_invalid') {
        // W4 slice 7: nothing was posted; a second owner/manager may approve this exact sale above the limit.
        setCompleteError(err?.response?.data?.error ?? 'Credit limit would be exceeded.');
        setOverLimit({ managerApprovalTokenId });
        return;
      }
      if (code === 'credit_sale_forbidden') {
        // C4 final run, G-02: definite refusals - nothing was posted.
        setCompleteError(err?.response?.data?.error ?? 'Credit sale refused.');
        if (selectedCustomer) creditLimitService.check(selectedCustomer.id, 0).then(setCreditInfo).catch(() => {});
        return;
      }
      if (code === 'reprice_acknowledgement_required') {
        setRepriceMessage(
          err?.response?.data?.error ??
            'The bill total has changed since this bill was opened. Please re-check prices and try again.'
        );
        setCompleteError(null);
        return;
      }

      if (!isCertainFailure) {
        setPendingOperationMessage(UNCERTAIN_SALE_TEXT);
        setPendingKind('uncertain');
        setPendingKey(salesService.getPendingOperationKey());
        setPendingOperationBlocksSale(true);
      }

      setCompleteError(err?.response?.data?.error ?? 'Failed to complete sale. Please try again.');
    } finally {
      sendingRef.current = false;
      setCompleting(false);
    }
  };

  // W5.1-1 (POS-01..06, POS-12..17; check W5.1-01): the full-screen counter. It uses the same bill state,
  // handlers and server checks as the page; only the layout and the keys are its own.
  const renderCounter = () => {
    const summary = tenderSummary(calc.grandTotal, paymentSplits, sellOnCredit);
    const quantity = cartItems.reduce((s, c) => s + c.quantity, 0);
    const k = counterKeys;
    const closeAndScan = (close: () => void) => () => { close(); backToScan(); };
    // P2 (productization): the counter in the layout of Aliya's design package, rebuilt here (her code was not
    // copied): a dark top bar, scan and customer, the bill lines on the left, the bill summary with To pay and Pay
    // on the right above the item search, and every key also a button. Same state, handlers and checks as before.
    const off = calc.itemDiscountTotal + calc.invoiceDiscountAmount;
    const run = (action: CounterAction) => counterActions[action]();
    return (
      <div data-testid="counter" className="rms-counter-page">
        <header className="rms-counter-top">
          <strong className="rms-counter-name"><Icon name="sales" /> Counter</strong>
          <span data-testid="counter-place" className="rms-counter-place">
            <ShiftStatusBanner inline refreshKey={shiftCheck} />
            {payeeShop && <span className="rms-counter-entity">{payeeShop.legalEntityName}</span>}
          </span>
          <span className="grow" />
          <span className="rms-counter-cashier">{user?.fullName ?? ''}</span>
          <button type="button" className="rms-button" onClick={() => { if (billOpen) { setCounterNote('Hold or clear the open bill before leaving the counter.'); return; } navigate('/billing/pos'); }}>
            <Icon name="exit" size={16} /> Leave counter
          </button>
        </header>

        <section className="rms-counter-input" aria-label="Scan and customer">
          <div data-counter-keys>
            <ScannerInput ref={scannerRef} onScan={handleScan} profile={scannerProfile} />
          </div>
          {/* P5d: the customer is chosen in a window (F10), as the item is; the box shows who is on the bill. */}
          <div ref={customerBoxRef} data-counter-keys className="rms-counter-customer">
            {selectedCustomer ? (
              <div className="rms-customer-chosen" data-testid="counter-customer">
                <button type="button" className="rms-customer-box" onClick={() => counterActions.customer()}>
                  <strong>{selectedCustomer.name}</strong>{selectedCustomer.mobileNumber ? <span> · {selectedCustomer.mobileNumber}</span> : null}
                </button>
                <button type="button" className="rms-button" aria-label="Remove customer" onClick={() => { setSelectedCustomer(null); setSellOnCredit(false); }}>×</button>
              </div>
            ) : (
              <button type="button" className="rms-customer-box is-empty" data-testid="counter-customer" onClick={() => counterActions.customer()}>
                Customer (name or mobile), empty for walk-in <kbd>{k.customer}</kbd>
              </button>
            )}
          </div>
          <div className="full">
            {topNotices}
            {counterNote && (
              <p role="alert" data-testid="counter-note" className="ui-note is-danger">
                {counterNote} <button type="button" className="rms-button" onClick={() => setCounterNote(null)}>OK</button>
              </p>
            )}
            {sellOnCredit && creditError && !getCreditSaleError(calc.grandTotal, paymentSplits) && (
              <p className="rms-error" data-testid="pos-credit-error">{creditError}</p>
            )}
            {creditOverLimit && creditInfo && (
              <p className="ui-note is-warning" data-testid="pos-credit-over-limit">
                Credit of ₹{creditPortion.toFixed(2)} is above the available credit of ₹{creditInfo.availableCredit.toFixed(2)}. A second owner or manager must approve it when you complete the sale.
              </p>
            )}
            {cartError && cartItems.length > 0 && <p className="rms-error">{cartError}</p>}
            {draftWarnings.length > 0 && (
              <p className="rms-error">Draft warnings - review before completing: {draftWarnings.join(' · ')}</p>
            )}
            {completeError && <p role="alert" className="rms-error">{completeError}</p>}
          </div>
        </section>

        <div className="rms-counter-body">
          <div data-testid="counter-grid" className="rms-counter-lines">
            <BillingCartPanel layout="table" items={cartItems} onUpdateQuantity={handleUpdateQuantity} onRemove={handleRemove} onUpdateLineDiscount={handleUpdateLineDiscount} onUpdatePrice={handleUpdatePrice} onUpdateRate={canChooseRate ? handleUpdateRate : undefined} rateNames={rateNames} onUpdateUnit={handleUpdateUnit} />
            <GstSummaryPanel items={cartItems} invoiceDiscountType={invoiceDiscountType} invoiceDiscountValue={invoiceDiscountValue} />
          </div>
          <div className="rms-counter-side">
            <section className="rms-counter-totals" aria-label="Bill summary" data-counter-keys data-testid="counter-payable-bar">
              <h2>Bill summary</h2>
              <CounterBillHeader nextNumber={nextInvoiceNumber} lastSaved={lastSavedBill} />
              <dl>
                <dt>Items</dt><dd>{cartItems.length} {cartItems.length === 1 ? 'line' : 'lines'} · qty {quantity}</dd>
                <dt>Before discount</dt><dd>₹{calc.subTotal.toFixed(2)}</dd>
                <dt>Discount</dt><dd>₹{off.toFixed(2)}</dd>
                <dt>Taxable value</dt><dd>₹{calc.taxableTotal.toFixed(2)}</dd>
                <dt>GST</dt><dd>₹{calc.gstTotal.toFixed(2)}</dd>
              </dl>
              <div className="rms-counter-painter">{painterBox}</div>
              {selectedCustomer && canSellOnCredit && <div className="rms-counter-credit">{creditControls}</div>}
              <div className="rms-counter-discount">
                <DiscountControls label="Bill discount" invoiceDiscountType={invoiceDiscountType} invoiceDiscountValue={invoiceDiscountValue} subtotal={calc.subTotal} onChange={(type, value) => { setInvoiceDiscountType(type); setInvoiceDiscountValue(value); }} />
              </div>
              <div className="rms-counter-due">
                <div className="rms-counter-pay" aria-live="polite">To pay <strong data-testid="counter-net-payable">₹{summary.payable.toFixed(2)}</strong></div>
                {reconciliationError && cartItems.length > 0 && !tenderOpen && (
                  <p className="rms-muted rms-counter-hint">Payment: {reconciliationError} Press {k.tender}.</p>
                )}
                <button type="button" className="rms-button rms-button-primary" data-testid="counter-pay" disabled={cartItems.length === 0} onClick={() => run('tender')}>
                  Pay <kbd>{k.tender}</kbd>
                </button>
              </div>
            </section>
          </div>
        </div>
        <ShortcutBar keys={k} onRun={run} available={{
          tender: cartItems.length > 0, complete: !completeBlocked, hold: cartItems.length > 0 && !holding && !completing,
          clearBill: cartItems.length > 0, recall: !resuming,
        }} />
        {sharedDialogs}
        {/* P5d: Find an item (F2) as a window over the bill, in the design package's look. Always mounted so an
            unknown scan can fill it; Up / Down, Enter adds and returns to the scan box; Esc goes back. */}
        <div className={`rms-window-back rms-find-back${findOpen ? '' : ' is-hidden'}`} data-testid="counter-find"
          onMouseDown={(e) => { if (e.target === e.currentTarget) { setFindOpen(false); backToScan(); } }}
          onKeyDown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); setFindOpen(false); backToScan(); } }}>
          <div className="rms-window rms-find-window" role="dialog" aria-modal="true" aria-label="Find an item" aria-hidden={!findOpen}>
            <div className="rms-window-head"><h2>Find an item</h2></div>
            <div className="rms-counter-find" data-counter-keys>
              <ProductSearchPanel ref={searchPanelRef} onSelect={(item) => {
                if (invoiceRef.current) { setCounterNote('Not added: the saved bill is still shown. Press Esc for the next bill.'); return false; }
                const added = handleSelect(item); setFindOpen(false); backToScan(); return added === true;
              }} />
            </div>
            <p className="rms-muted rms-find-help">Type a name or code. Up / Down, then Enter. Esc: back.</p>
          </div>
        </div>
        {customerOpen && (
          <div className="rms-window-back" data-testid="counter-customer-window"
            onMouseDown={(e) => { if (e.target === e.currentTarget && !newCustomerSaving) closeCustomerWindow(); }}
            onKeyDown={(e) => {
              if (e.key !== 'Escape') return;
              e.stopPropagation();
              if (newCustomer) { if (!newCustomerSaving) backToCustomerSearch(); } else closeCustomerWindow();
            }}>
            <div className="rms-window rms-find-window rms-customer-window" role="dialog" aria-modal="true" aria-label={newCustomer ? 'New customer' : 'Find a customer'}>
              <div className="rms-window-head rms-customer-head">
                <h2>{newCustomer ? 'New customer' : 'Find a customer'}</h2>
                {!newCustomer && (
                  <button type="button" className="ui-button is-primary" data-testid="customer-new"
                    onClick={() => { setNewCustomerError(''); setNewCustomer(newCustomerPrefill(customerTerm.trim())); }}>
                    + New customer
                  </button>
                )}
              </div>
              {newCustomer ? (
                <div className="rms-counter-find" data-testid="counter-new-customer">
                  <CustomerForm prefill={newCustomer} submitting={newCustomerSaving} error={newCustomerError}
                    onCancel={backToCustomerSearch} onSubmit={createCustomerAtCounter} />
                </div>
              ) : (
                <div className="rms-counter-find">
                  <CustomerSearchWidget onSelect={(c) => { setSelectedCustomer(c); closeCustomerWindow(); }}
                    onCreateNew={(term) => { setNewCustomerError(''); setNewCustomer(newCustomerPrefill(term)); }}
                    onSearchTermChange={setCustomerTerm}
                    placeholder="Name or mobile number" />
                </div>
              )}
              <p className="rms-muted rms-find-help">{newCustomer
                ? 'Name and mobile number are needed. Create Customer saves it and puts it on this bill. Esc: back to search.'
                : 'Type a name or mobile number and choose, or add a new customer. Esc: back (walk-in).'}</p>
            </div>
          </div>
        )}
        {tenderOpen && (
          <CounterTenderDialog
            payable={calc.grandTotal} lines={cartItems.length} quantity={quantity}
            splits={paymentSplits} onChange={setPaymentSplits}
            creditMode={sellOnCredit} creditBlocked={!!creditError} upiPayee={upiPayee}
            canComplete={!completeBlocked} completing={completing} completeKey={k.complete}
            onComplete={() => { setTenderOpen(false); handleCompleteSale(); }}
            onClose={closeAndScan(() => setTenderOpen(false))}
            error={completeError}
          />
        )}
        {previousOpen && (
          <PreviousBillsDialog
            bills={counterBills}
            billOpen={billOpen}
            onReprint={(id) => window.open(`/receipts/${id}/print`, '_blank')}
            onReturn={(id) => navigate('/returns/process', { state: { saleId: id } })}
            onOpenInvoice={(id) => navigate(`/invoices/${id}`)}
            onFindInvoice={async (number) => {
              try {
                const res = await apiClient.get('/returns/by-invoice-number/items', { params: { invoiceNumber: number } });
                const id = res.data?.saleId;
                if (!id) return 'Bill not found. Check the invoice number.';
                navigate('/returns/process', { state: { saleId: id } });
                return null;
              } catch {
                return 'Bill not found, or it belongs to a shop you cannot see. Check the invoice number.';
              }
            }}
            onClose={closeAndScan(() => setPreviousOpen(false))}
          />
        )}
        {keysOpen && (
          <CounterKeysDialog keys={counterKeys} onSaved={setCounterKeys} onClose={closeAndScan(() => setKeysOpen(false))} />
        )}
        {confirmClearOpen && (
          <CounterDialog title="Clear this bill?" width="420px" testId="counter-clear-dialog" onClose={closeAndScan(() => setConfirmClearOpen(false))}>
            <p style={{ fontSize: '13px' }}>The items are removed from the screen only. Nothing was saved for this bill, so no stock, payment or invoice changes.</p>
            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '8px' }}>
              <button type="button" onClick={closeAndScan(() => setConfirmClearOpen(false))}>No, keep it (Esc)</button>
              <button type="button" data-autofocus data-testid="counter-clear-yes"
                onClick={closeAndScan(() => { setConfirmClearOpen(false); setCartItems([]); setPaymentSplits([]); })}>Yes, clear (Enter)</button>
            </div>
          </CounterDialog>
        )}
      </div>
    );
  };

  // W5.1-1: parts shown by both this page and the full-screen counter (same state, same checks).
  const topNotices = (
    <>
      {estimateNote && (
        <p role="status" data-testid="pos-estimate-note" style={{ fontSize: '13px', margin: '8px 0' }}>{estimateNote}</p>
      )}
      {repriceMessage && (
        <div style={{ marginBottom: '16px', padding: '12px 16px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-danger)', background: '#fff5f5' }}>
          <div style={{ fontSize: '13px', color: 'var(--rs-danger)', fontWeight: 600, marginBottom: '8px' }}>{repriceMessage}</div>
          <div style={{ fontSize: '12px', color: 'var(--rs-neutral-600)', marginBottom: '10px' }}>
            Prices have changed while this bill was open. Clear the cart and re-search the affected products to load current prices, then try Complete Sale again.
          </div>
          <button
            onClick={() => { setRepriceMessage(null); setCartItems([]); }}
            style={{ padding: '6px 14px', borderRadius: 'var(--rs-radius)', border: 'none', background: 'var(--rs-danger)', color: 'var(--rs-white)', fontSize: '12px', fontWeight: 600, cursor: 'pointer' }}
          >
            Clear cart and re-search
          </button>
        </div>
      )}
      {pendingOperationMessage && (
        <PendingSaleNotice
          message={pendingOperationMessage}
          operationKey={pendingKey}
          kind={pendingKind}
          checking={pendingChecking}
          onCheck={() => { void checkPendingOperation(); }}
          onStartNext={startNextAfterSavedPending}
          onDismiss={dismissPendingOperation}
        />
      )}
    </>
  );

  const painterBox = (
    <>
      <PainterPicker value={painter.id} onChange={(id, name) => { setPainter({ id, name }); setPainterNotice(null); }} disabled={!!invoice} />
      {painterNotice && (
        <span role="status" data-testid="painter-notice" style={{ fontSize: '12px', color: painterNotice.ok ? 'var(--rs-success, #1f7a4d)' : 'var(--rs-danger)' }}>{painterNotice.text}</span>
      )}
    </>
  );

  const creditControls = (
    <>
        {/* C4 final run, G-02: credit sale - owner/manager, selected customer only */}
        {selectedCustomer && canSellOnCredit ? (
          <div style={{ display: 'flex', alignItems: 'center', gap: '10px', fontSize: '12px', color: 'var(--rs-neutral-600)' }} data-testid="pos-credit-controls">
            <label style={{ display: 'flex', alignItems: 'center', gap: '6px', fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)', cursor: creditInfo?.creditEnabled ? 'pointer' : 'not-allowed' }}>
              <input
                type="checkbox"
                checked={sellOnCredit}
                disabled={!creditInfo?.creditEnabled}
                onChange={(e) => setSellOnCredit(e.target.checked)}
                data-testid="pos-sell-on-credit"
              />
              Sell on credit
            </label>
            {creditInfo ? (
              creditInfo.creditEnabled
                ? <span>Limit ₹{(creditInfo.approvedLimit ?? 0).toFixed(2)} · Owed ₹{creditInfo.currentExposure.toFixed(2)} · Available ₹{creditInfo.availableCredit.toFixed(2)}</span>
                : <span>No approved credit limit</span>
            ) : <span>Checking credit...</span>}
          </div>
        ) : null}
    </>
  );

  const customerBar = (
    <>
      <div style={{ background: 'var(--rs-white)', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', padding: '12px 16px', marginBottom: '16px', display: 'flex', alignItems: 'center', gap: '12px' }}>
        <span style={{ fontSize: '13px', fontWeight: 500, color: 'var(--rs-neutral-900)', whiteSpace: 'nowrap' }}>Customer</span>
        {selectedCustomer ? (
          <div style={{ display: 'flex', alignItems: 'center', gap: '8px', background: 'var(--rs-primary-tint)', borderRadius: '20px', padding: '4px 12px 4px 10px' }}>
            <span style={{ fontSize: '13px', fontWeight: 600, color: 'var(--rs-primary)' }}>{selectedCustomer.name}</span>
            <button onClick={() => setSelectedCustomer(null)} style={{ background: 'none', border: 'none', cursor: 'pointer', color: 'var(--rs-neutral-600)' }}>X</button>
          </div>
        ) : null}
        {/* W5 slice 1: painter who brought the bill (optional). P2b: on the counter it sits in the bill summary. */}
        {!counterMode && painterBox}
        {!counterMode && creditControls}
        {!selectedCustomer ? (
          <div style={{ flex: 1, maxWidth: '380px' }}>
            <CustomerSearchWidget onSelect={(c) => setSelectedCustomer(c)} placeholder="Search customer (optional - skip for walk-in)" />
          </div>
        ) : null}
      </div>
    </>
  );

  const sharedDialogs = (
    <>
      {draftPickerOpen && (
        <div className="rms-window-back" style={{ alignItems: 'center', zIndex: 1000 }}>
          <div className="rms-window is-legacy" style={{ width: '560px', maxHeight: '70vh' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '12px' }}>
              <h3 style={{ margin: 0, color: 'var(--rs-neutral-900)' }}>Resume a Draft</h3>
              <button onClick={() => setDraftPickerOpen(false)} style={{ background: 'none', border: 'none', cursor: 'pointer', fontSize: '16px', color: 'var(--rs-neutral-600)' }}>X</button>
            </div>
            {availableDrafts.length === 0 ? (
              <p style={{ fontSize: '13px', color: 'var(--rs-neutral-600)' }}>No drafts available.</p>
            ) : (
              <ul style={{ listStyle: 'none', padding: 0, margin: 0 }}>
                {availableDrafts.map((d: any, i: number) => (
                  <li key={d.id} style={{ padding: '10px 12px', border: '1px solid var(--rs-neutral-300)', borderRadius: 'var(--rs-radius)', marginBottom: '8px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                    <div>
                      <div style={{ fontSize: '13px', fontWeight: 600, color: 'var(--rs-neutral-900)' }}>{d.referenceNote || '(no note)'}</div>
                      <div style={{ fontSize: '11px', color: 'var(--rs-neutral-600)' }}>Last saved: {new Date(d.lastModifiedAt).toLocaleString()} · Revision {d.revision}</div>
                    </div>
                    <button autoFocus={i === 0} onClick={() => handlePickDraft(d)} disabled={resuming} style={{ padding: '6px 14px', borderRadius: 'var(--rs-radius)', border: 'none', background: 'var(--rs-primary)', color: 'var(--rs-white)', fontSize: '12px', fontWeight: 600, cursor: resuming ? 'not-allowed' : 'pointer' }}>
                      {resuming ? 'Loading...' : 'Resume'}
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </div>
      )}
      {pendingApproval && (
        <ManagerApprovalDialog
          reason={pendingApproval.reason}
          cartPayload={pendingApproval.cartPayload}
          onApprove={(tokenId) => pendingApproval.proceed(tokenId)}
          onCancel={() => setPendingApproval(null)}
        />
      )}
      {overLimit && selectedCustomer && (
        <CreditOverLimitApproval
          customerId={selectedCustomer.id}
          creditAmount={Math.round((calc.grandTotal - tenderedTotal) * 100) / 100}
          onApproved={(tokenId) => { const m = overLimit.managerApprovalTokenId; setOverLimit(null); void handleCompleteSaleApproved(m, tokenId); }}
          onCancel={() => setOverLimit(null)}
        />
      )}
      {invoice && <InvoiceView invoice={invoice} onClose={() => { setInvoice(null); resetForNextSale(); }} />}
    </>
  );

  if (counterMode) return renderCounter();

  // P2 (productization): the billing page in the page layout of the design package: title and Resume at the top,
  // customer and scan, then the item search on the left and the bill with its payment on the right.
  return (
    <div className="ui-page rms-pos-page">
      <ShiftStatusBanner refreshKey={shiftCheck} />
      {topNotices}
      <div className="ui-head">
        <div><h1 className="ui-title">POS Billing</h1><p className="ui-sub">Scan or find items, take the payment and complete the sale. For the full-screen counter use Counter.</p></div>
        <button type="button" className="rms-button" onClick={handleResumeDraft} disabled={resuming}>
          {resuming ? 'Resuming...' : 'Resume Last Draft'}
        </button>
      </div>

      {customerBar}

      {/* C3 DEC-05: scanner fast-path - always focusable, Enter submits */}
      <div className="ui-panel rms-pos-scan">
        <ScannerInput ref={scannerRef} onScan={handleScan} profile={scannerProfile} />
      </div>

      <div className="rms-pos-body">
        <div className="ui-panel rms-pos-find">
          <ProductSearchPanel ref={searchPanelRef} onSelect={handleSelect} />
        </div>
        <div className="ui-panel rms-pos-bill">
          <BillingCartPanel items={cartItems} onUpdateQuantity={handleUpdateQuantity} onRemove={handleRemove} onUpdateLineDiscount={handleUpdateLineDiscount} onUpdatePrice={handleUpdatePrice} onUpdateRate={canChooseRate ? handleUpdateRate : undefined} rateNames={rateNames} onUpdateUnit={handleUpdateUnit} />
          <DiscountControls invoiceDiscountType={invoiceDiscountType} invoiceDiscountValue={invoiceDiscountValue} subtotal={calc.subTotal} onChange={(type, value) => { setInvoiceDiscountType(type); setInvoiceDiscountValue(value); }} />
          <GstSummaryPanel items={cartItems} invoiceDiscountType={invoiceDiscountType} invoiceDiscountValue={invoiceDiscountValue} />
          <div className="rms-counter-pay rms-pos-topay">To pay <strong data-testid="pos-to-pay">₹{calc.grandTotal.toFixed(2)}</strong></div>
          <PaymentCapturePanel grandTotal={calc.grandTotal} splits={paymentSplits} onChange={setPaymentSplits} creditMode={sellOnCredit} creditBlocked={!!creditError} upiPayee={upiPayee} />
          {/* Tender problems are shown by the payment panel; here only customer/limit ones. */}
          {sellOnCredit && creditError && !getCreditSaleError(calc.grandTotal, paymentSplits) && (
            <p style={{ color: 'var(--rs-danger)', fontSize: '12px', marginTop: '8px' }} data-testid="pos-credit-error">{creditError}</p>
          )}
          {creditOverLimit && creditInfo && (
            <p style={{ color: 'var(--rs-warning, #8a5a00)', fontSize: '12px', marginTop: '8px' }} data-testid="pos-credit-over-limit">
              Credit of ₹{creditPortion.toFixed(2)} is above the available credit of ₹{creditInfo.availableCredit.toFixed(2)}.
              When you complete the sale, a second owner or manager must approve it.
            </p>
          )}

          {cartError && <p style={{ color: 'var(--rs-danger)', fontSize: '12px', marginTop: '8px' }}>{cartError}</p>}

          {draftWarnings.length > 0 && (
            <div style={{ marginTop: '12px', padding: '10px 12px', borderRadius: 'var(--rs-radius)', border: '1px solid var(--rs-danger)', background: '#fff5f5' }}>
              <p style={{ margin: 0, fontSize: '12px', fontWeight: 600, color: 'var(--rs-danger)' }}>
                Draft warnings — review before completing:
              </p>
              <ul style={{ margin: '6px 0 0 0', paddingLeft: '18px', fontSize: '12px', color: 'var(--rs-danger)' }}>
                {draftWarnings.map((w, i) => (<li key={i}>{w}</li>))}
              </ul>
            </div>
          )}
          <div className="rms-pos-actions">
            <button type="button" className="rms-button" onClick={handleHoldDraft} disabled={cartItems.length === 0 || holding || completing}>
              {holding ? 'Holding...' : 'Hold Draft'}
            </button>
            <button type="button" className="rms-button rms-button-primary" onClick={handleCompleteSale} disabled={completeBlocked}>
              {completing ? 'Completing Sale...' : 'Complete Sale'}
            </button>
          </div>
          {completeError && <p style={{ color: 'var(--rs-danger)', fontSize: '12px', marginTop: '8px' }}>{completeError}</p>}
        </div>
      </div>
      {sharedDialogs}
    </div>
  );
}