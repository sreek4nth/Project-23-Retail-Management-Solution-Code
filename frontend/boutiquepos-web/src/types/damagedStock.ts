// src/types/damagedStock.ts
// C4 follow-up: DisposeStock existed on the backend (DamagedStockController)
// with zero frontend wiring - no screen, and (until this follow-up) no API
// endpoint at all to obtain the manager-approval token it requires for
// Quarantine/WriteOff/Reinstatement.

export type StockDisposition = 'Sellable' | 'Damaged' | 'Quarantined' | 'WrittenOff';

export interface RequestDamagedStockTokenRequest {
  productVariantId: string;
  quantity:         number;
  from:             StockDisposition;
  to:               StockDisposition;
  reason:           string;
  managerEmail:     string;
  pin:              string;
}

export interface RequestDamagedStockTokenResponse {
  approvalTokenId: string;
  managerName:     string;
  expiresAt:       string;
}

export interface DisposeStockRequest {
  productVariantId: string;
  quantity:         number;
  from:             StockDisposition;
  to:               StockDisposition;
  approvalTokenId?: string;
  reason:           string;
}

export interface DisposeStockResponse {
  productVariantId:    string;
  sellableAfter:        number;
  damagedAfter:         number;
  quarantinedAfter:     number;
  writtenOffAfter:      number;
  totalCostValueAfter:  number;
}
