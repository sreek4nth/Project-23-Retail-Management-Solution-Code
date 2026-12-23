// W5.1-0b (F-69, W5.1-01): quick scans are not lost. A USB scanner types the code and Enter very fast; the next
// scan can arrive while the previous code is still being looked up. Every Enter is kept and looked up once, in
// order, and the box stays open for typing while a lookup runs. A failure names its code.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import ScannerInput, { type ScanResult } from './ScannerInput';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let root: Root;
let box: HTMLDivElement;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

const input = () => box.querySelector('[data-testid="scanner-input"]') as HTMLInputElement;

function type(text: string) {
  const el = input();
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
  setter.call(el, text);
  el.dispatchEvent(new Event('input', { bubbles: true }));
}
function enter() {
  input().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
}

describe('Scanner input (W5.1-0b)', () => {
  it('keeps every scan made while an earlier one is being looked up, each once and in order', async () => {
    const pending: Array<(r: ScanResult) => void> = [];
    const onScan = vi.fn((_code: string) => new Promise<ScanResult>((resolve) => pending.push(resolve)));
    await act(async () => { root.render(<ScannerInput onScan={onScan} />); });

    await act(async () => { type('8901000000011'); enter(); });
    expect(onScan).toHaveBeenCalledTimes(1);
    expect(input().disabled).toBe(false);
    expect(input().value).toBe('');

    // Two more scans (one a deliberate repeat) arrive before the first answer.
    await act(async () => { type('8901000000028'); enter(); });
    await act(async () => { type('8901000000011'); enter(); });
    expect(onScan).toHaveBeenCalledTimes(1);   // looked up one after another
    expect(box.querySelector('[data-testid="scanner-waiting"]')!.textContent).toContain('3');

    await act(async () => { pending[0]({ ok: true }); });
    await act(async () => { pending[1]({ ok: false, message: 'No product matches that barcode' }); });
    await act(async () => { pending[2]({ ok: true }); });

    expect(onScan.mock.calls.map((c) => c[0])).toEqual(['8901000000011', '8901000000028', '8901000000011']);
    expect(box.querySelector('[data-testid="scanner-waiting"]')).toBeNull();
  });

  it('names the code of a scan that failed', async () => {
    const onScan = vi.fn(async (): Promise<ScanResult> => ({ ok: false, message: 'Out of stock' }));
    await act(async () => { root.render(<ScannerInput onScan={onScan} />); });
    await act(async () => { type('SYN-OUT-1'); enter(); });
    expect(box.querySelector('[data-testid="scanner-feedback"]')!.textContent).toBe('SYN-OUT-1: Out of stock');
  });

  it('an empty Enter sends nothing', async () => {
    const onScan = vi.fn(async (): Promise<ScanResult> => ({ ok: true }));
    await act(async () => { root.render(<ScannerInput onScan={onScan} />); });
    await act(async () => { enter(); });
    expect(onScan).not.toHaveBeenCalled();
  });
});
