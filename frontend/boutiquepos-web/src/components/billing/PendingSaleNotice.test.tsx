// W5.1-0d (F-73): the notice offers only the actions that are safe for what is known about the bill.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import PendingSaleNotice, { type PendingSaleKind } from './PendingSaleNotice';

(globalThis as unknown as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let box: HTMLDivElement; let root: Root;
beforeEach(() => { box = document.createElement('div'); document.body.appendChild(box); root = createRoot(box); });
afterEach(() => { act(() => root.unmount()); box.remove(); });

const labels = () => Array.from(box.querySelectorAll('button')).map((b) => b.textContent);
const show = (kind: PendingSaleKind, handlers = { onCheck: vi.fn(), onStartNext: vi.fn(), onDismiss: vi.fn() }) => {
  act(() => { root.render(<PendingSaleNotice message="m" operationKey="key-123" kind={kind} checking={false} {...handlers} />); });
  return handlers;
};

describe('pending sale notice (W5.1-0d)', () => {
  it('while the result is not known: Check status and the manual clear, with the operation ID', () => {
    const h = show('uncertain');
    expect(labels()).toEqual(['Check status', 'Dismiss']);
    expect(box.textContent).toContain('Operation ID: key-123');
    act(() => { (box.querySelector('button') as HTMLButtonElement).click(); });
    expect(h.onCheck).toHaveBeenCalledTimes(1);
    show('processing');
    expect(labels()).toEqual(['Check status', 'Dismiss']);
    show('unknown');
    expect(labels()).toEqual(['Check status', 'Dismiss']);
  });

  it('saved: only Start next bill; not saved: only Check status (Complete Sale resends with the same ID)', () => {
    const h = show('saved');
    expect(labels()).toEqual(['Start next bill']);
    act(() => { (box.querySelector('button') as HTMLButtonElement).click(); });
    expect(h.onStartNext).toHaveBeenCalledTimes(1);
    show('not_saved');
    expect(labels()).toEqual(['Check status']);
  });
});
