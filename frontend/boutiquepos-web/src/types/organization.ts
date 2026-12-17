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