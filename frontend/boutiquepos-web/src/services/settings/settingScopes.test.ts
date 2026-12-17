import { describe, it, expect } from 'vitest';
import { buildOwnerScopes } from './settingScopes';

const counter = { id: 'c1', code: 'C1', name: 'Front' };
const shop = { id: 's1', code: 'S1', name: 'Main', godowns: [], counters: [counter] };

describe('buildOwnerScopes', () => {
  it('always offers all shops', () => {
    expect(buildOwnerScopes([]).map((s) => s.level)).toEqual(['Group']);
  });

  it('lists each legal entity, shop and counter', () => {
    const scopes = buildOwnerScopes([{ id: 'e1', name: 'Sample', gstin: null, shops: [shop] }]);
    expect(scopes.map((s) => s.label))
      .toEqual(['All shops', 'Legal entity: Sample', 'Shop: S1', 'Counter: S1 / C1']);
    expect(scopes[3]).toMatchObject({ level: 'Counter', scopeId: 'c1', shopId: 's1', counterId: 'c1' });
  });

  it('works for a legal entity without shops', () => {
    const scopes = buildOwnerScopes([{ id: 'e1', name: 'Sample', gstin: null, shops: [] }]);
    expect(scopes[1].shopId).toBeUndefined();
  });
});