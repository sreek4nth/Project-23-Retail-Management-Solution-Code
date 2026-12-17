// W1 slice 4a: matches GET /api/organization/my-scope.
export interface MyShop {
  shopId: string;
  legalEntityId: string;
  legalEntityName: string;
  code: string;
  name: string;
  capabilities: string[];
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