import { describe, it, expect } from 'vitest';
import { getOrganizationError } from './organizationValidator';

const form = (values: object) => ({ name: 'Main', code: 'S1', gstin: '', ...values });

describe('getOrganizationError', () => {
  it('needs a name', () => {
    expect(getOrganizationError('shop', form({ name: '  ' }))).toBe('Enter a name.');
  });

  it('accepts a legal entity without GSTIN or code', () => {
    expect(getOrganizationError('entity', form({ code: '' }))).toBeNull();
  });

  it('checks the GSTIN shape', () => {
    expect(getOrganizationError('entity', form({ gstin: '32abcde1234f1z5' }))).toBeNull();
    expect(getOrganizationError('entity', form({ gstin: '32ABC' }))).toContain('GSTIN');
  });

  it('checks the code for shops, godowns and counters', () => {
    expect(getOrganizationError('shop', form({ code: 'shop-1' }))).toBeNull();
    expect(getOrganizationError('godown', form({ code: '' }))).toContain('Code');
    expect(getOrganizationError('counter', form({ code: 'C 1' }))).toContain('Code');
  });
});