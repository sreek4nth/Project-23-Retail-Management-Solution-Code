import { describe, it, expect } from 'vitest';
import { selectShop } from './selectShop';
import type { MyShop } from '../types/organization';

const shop = (id: string): MyShop => ({
  shopId: id, legalEntityId: 'e1', legalEntityName: 'Entity', code: id, name: id, capabilities: ['View'],
});

describe('selectShop', () => {
  it('uses the saved shop when it is still allowed', () => {
    expect(selectShop([shop('a'), shop('b')], 'b')?.shopId).toBe('b');
  });

  it('ignores a saved shop the user can no longer see', () => {
    expect(selectShop([shop('a'), shop('b')], 'removed')).toBeNull();
  });

  it('picks the only shop automatically', () => {
    expect(selectShop([shop('a')], null)?.shopId).toBe('a');
  });

  it('does not guess when there are several shops', () => {
    expect(selectShop([shop('a'), shop('b')], null)).toBeNull();
  });

  it('returns null when the user has no shop', () => {
    expect(selectShop([], 'a')).toBeNull();
  });
});