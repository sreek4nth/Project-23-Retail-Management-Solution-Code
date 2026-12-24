// W5.1-2a (HW-02, HW-04): the scan box with a scanner profile - the prefix is removed, Tab ends a code, and a repeat
// read within the window is not sent and is reported; a deliberate repeat after the window is sent.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import ScannerInput from './ScannerInput';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let root: Root; let box: HTMLDivElement; let now = 1000;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); now = 1000; vi.spyOn(performance, 'now').mockImplementation(() => now); });
afterEach(() => { act(() => root.unmount()); box.remove(); vi.restoreAllMocks(); });

const input = () => box.querySelector('[data-testid="scanner-input"]') as HTMLInputElement;
const scan = async (text: string, key: string) => {
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input(), text);
    input().dispatchEvent(new Event('input', { bubbles: true }));
  });
  await act(async () => { input().dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true })); });
};

describe('scan box with a scanner profile (W5.1-2a)', () => {
  it('removes the prefix, ends on Tab and ignores a repeat read within the window only', async () => {
    const onScan = vi.fn(async () => ({ ok: true }));
    await act(async () => { root.render(<ScannerInput onScan={onScan} profile={{ prefix: ']C1', terminator: 'Tab', duplicateWindowMs: 80, alias: 'Synthetic scanner', version: 2 }} />); });
    expect(box.textContent).toContain('Synthetic scanner v2');

    await scan(']C1SYN-EM1', 'Tab');
    expect(onScan).toHaveBeenLastCalledWith('SYN-EM1');
    now = 1040;
    await scan(']C1SYN-EM1', 'Tab');
    expect(onScan).toHaveBeenCalledTimes(1);
    expect(box.querySelector('[data-testid="scanner-feedback"]')?.textContent).toContain('ignored: the same code was read again within 80 ms');
    now = 1600;
    await scan(']C1SYN-EM1', 'Tab');
    expect(onScan).toHaveBeenCalledTimes(2);
  });

  it('without a profile Tab does not end a code and nothing is ignored', async () => {
    const onScan = vi.fn(async () => ({ ok: true }));
    await act(async () => { root.render(<ScannerInput onScan={onScan} />); });
    await scan('SYN-EM1', 'Tab');
    expect(onScan).not.toHaveBeenCalled();
    await scan('SYN-EM1', 'Enter');
    await scan('SYN-EM1', 'Enter');
    expect(onScan).toHaveBeenCalledTimes(2);
  });
});
