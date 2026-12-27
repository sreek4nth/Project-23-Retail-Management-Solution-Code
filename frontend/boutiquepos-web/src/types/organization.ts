// W1 slice 4a: matches GET /api/organization/my-scope.
export interface MyShop {
  shopId: string;
  legalEntityId: string;
  legalEntityName: string;
  code: string;
  name: string;
  capabilities: string[];
  // W2 slice 2a: active counters of the shop (to open a shift at one).
  counters?: MyCounter[];
}

export interface MyCounter {
  counterId: string;
  code: string;
  name: string;
}

export interface MyShopScope {
  allShops: boolean;
  shops: MyShop[];
}

// W1 slice 4b: matches GET /api/organization/structure.
export interface LocationNode {
  id: string;
  code: string;
  name: string;
}

export interface ShopNode {
  id: string;
  code: string;
  name: string;
  godowns: LocationNode[];
  counters: LocationNode[];
}

export interface LegalEntityNode {
  id: string;
  name: string;
  gstin: string | null;
  shops: ShopNode[];
}

export type OrganizationKind = 'entity' | 'shop' | 'godown' | 'counter';

// One form is used for all four kinds. Only a legal entity uses gstin; the others use code.
export interface OrganizationFormData {
  name: string;
  code: string;
  gstin: string;
}

// W1 slice 4c: staff access. Names match ShopCapability in the backend.
export type ShopCapability =
  | 'View'
  | 'Sell'
  | 'Refund'
  | 'ManageStock'
  | 'ViewCost'
  | 'OverrideRate'
  | 'Export'
  | 'ManageShop';

export interface StaffMember {
  id: string;
  fullName: string;
  email: string;
  role: string;
}

// W6-C06: a staff login (manager or cashier), also when switched off.
export interface StaffAccount {
  id: string;
  fullName: string;
  email: string;
  role: 'StoreManager' | 'Cashier';
  isActive: boolean;
  activeShopGrants: number;
}

export interface ShopGrant {
  id: string;
  userId: string;
  shopId: string;
  capability: ShopCapability;
  expiresAt: string | null;
}

export interface GrantRequest {
  userId: string;
  shopId: string;
  capability: ShopCapability;
  expiresAt: string | null;
}