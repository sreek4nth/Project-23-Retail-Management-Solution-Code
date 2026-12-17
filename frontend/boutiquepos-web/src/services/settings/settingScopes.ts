import type { LegalEntityNode } from '../../types/organization';
import type { SettingScope } from '../../types/settings';

// The API uses this empty id for "all shops".
const EMPTY_ID = '00000000-0000-0000-0000-000000000000';

// The places where the owner can set a value: all shops, then each legal entity, shop and counter.
export function buildOwnerScopes(entities: LegalEntityNode[]): SettingScope[] {
  const scopes: SettingScope[] = [{ id: 'group', label: 'All shops', level: 'Group', scopeId: EMPTY_ID }];

  for (const entity of entities) {
    scopes.push({
      id: entity.id,
      label: `Legal entity: ${entity.name}`,
      level: 'LegalEntity',
      scopeId: entity.id,
      shopId: entity.shops[0]?.id, // the API reads a legal entity value through one of its shops
    });
    for (const shop of entity.shops) {
      scopes.push({ id: shop.id, label: `Shop: ${shop.code}`, level: 'Shop', scopeId: shop.id, shopId: shop.id });
      for (const counter of shop.counters) {
        scopes.push({
          id: counter.id,
          label: `Counter: ${shop.code} / ${counter.code}`,
          level: 'Counter',
          scopeId: counter.id,
          shopId: shop.id,
          counterId: counter.id,
        });
      }
    }
  }
  return scopes;
}