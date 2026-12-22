// W3 slice 9: the OPTIONAL outside reading provider (default off; no adapter installed in this build).
export interface ProviderAdapterInfo {
  code: string;
  displayName: string;
  models: string[];
  isTestDouble: boolean;
  allowedByServer: boolean;
}

export interface ProviderSettings {
  isEnabled: boolean;
  adapterCode?: string | null;
  model?: string | null;
  credentialReference?: string | null;
  timeoutSeconds: number;
  maxFileMb: number;
  maxPages: number;
  monthlyCallLimit: number;
  monthlyCostLimit: number;
  estimatedCostPerCall: number;
  allowedSupplierIds: string[];
  version: number;
  connectionTestPassed: boolean;
  lastProbeOkAt?: string | null;
}

export interface ProviderUsageItem {
  occurredAt: string;
  kind: string;
  outcome: string;
  adapterCode: string;
  model?: string | null;
  durationMs: number;
  inputUnits: number;
  outputUnits: number;
  estimatedCost: number;
  isTestDouble: boolean;
  error?: string | null;
  supplierDocumentId?: string | null;
}

export interface ProviderOverview {
  settings: ProviderSettings;
  adapters: ProviderAdapterInfo[];
  callsThisMonth: number;
  estimatedCostThisMonth: number;
  recentUsage: ProviderUsageItem[];
  note: string;
}
