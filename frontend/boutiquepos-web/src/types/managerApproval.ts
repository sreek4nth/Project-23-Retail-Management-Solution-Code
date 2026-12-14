// C3 DEC-06: manager PIN approval types.
// Mirrors the request/response DTOs from
// BoutiquePOS.Application.Features.ManagerApproval.*

export interface SetManagerPinRequest {
  pin: string;
}

export interface SetManagerPinResponse {
  managerUserId: string;
  managerName: string;
  pinSetAt: string;
}

export interface VerifyManagerPinCartItem {
  productVariantId: string;
  quantity: number;
  lineDiscountType?: string;
  lineDiscountValue?: number;
  // C4 P0-5: the approved manual selling price, bound into the token.
  overrideUnitPrice?: number;
}

export interface VerifyManagerPinRequest {
  managerEmail: string;
  pin: string;
  // C3 Item 2b: financial payload being approved. Backend binds the token
  // to these fields; a sale that does not match will be rejected at consumption.
  items?: VerifyManagerPinCartItem[];
  invoiceDiscountType?: string;
  invoiceDiscountValue?: number;
  acknowledgedGrandTotal?: number;
}

export interface VerifyManagerPinResponse {
  approvalTokenId: string;
  managerName: string;
  expiresAt: string;
}