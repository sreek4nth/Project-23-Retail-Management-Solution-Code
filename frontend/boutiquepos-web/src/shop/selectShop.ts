import type { MyShop } from '../types/organization';

// Which shop is current? The saved one if the user may still see it;
// otherwise the only shop; otherwise none, so the user must choose.
export function selectShop(shops: MyShop[], savedShopId: string | null): MyShop | null {
  const saved = shops.find((s) => s.shopId === savedShopId);
  if (saved) return saved;
  return shops.length === 1 ? shops[0] : null;
}