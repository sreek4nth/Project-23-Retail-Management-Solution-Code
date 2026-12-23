// W5 slice 5 (W5-05; UX-06): no screen shows the old product name. Every source file is read; comments and the API's
// role value "BoutiqueOwner" (inherited from the C4 baseline, shown on screen as "Owner") are left out; nothing else
// may contain "Boutique". The window title is the product name.
import { describe, it, expect } from 'vitest';
import { roleLabel } from './services/roleLabel';

const sources = import.meta.glob(['./**/*.ts', './**/*.tsx', '!./**/*.test.ts', '!./**/*.test.tsx'], {
  query: '?raw', import: 'default', eager: true,
}) as Record<string, string>;
const html = import.meta.glob('../index.html', { query: '?raw', import: 'default', eager: true }) as Record<string, string>;

const visible = (text: string) => text
  .replace(/\/\*[\s\S]*?\*\//g, '')
  .replace(/(^|[^:])\/\/.*$/gm, '$1')
  .replace(/BoutiqueOwner/g, '');

describe('Branding (W5 slice 5)', () => {
  it('no screen text, placeholder or link uses the old product name', () => {
    const files = Object.entries(sources);
    expect(files.length).toBeGreaterThan(100);
    const hits = files.filter(([, text]) => /boutique/i.test(visible(text))).map(([name]) => name);
    expect(hits).toEqual([]);
  });

  it('the window title is the product name', () => {
    const page = Object.values(html)[0];
    expect(page).toMatch(/<title>Retail Management Solution<\/title>/);
    expect(page).not.toMatch(/boutique/i);
  });

  it('roles are shown by their plain names', () => {
    expect([roleLabel('BoutiqueOwner'), roleLabel('StoreManager'), roleLabel('Cashier'), roleLabel('SuperAdmin')])
      .toEqual(['Owner', 'Manager', 'Cashier', 'Super admin']);
  });
});
