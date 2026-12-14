// C3 DEC-05: pure-logic tests for the keyboard shortcut helpers.
// No React rendering, no @testing-library/react - matches the existing
// suite convention (see POSBillingPage.*.test.tsx).

import { describe, it, expect } from 'vitest';
import { isTextEntry, eventToShortcut } from './useKeyboardShortcuts';

function fakeKey(overrides: Partial<KeyboardEvent>): KeyboardEvent {
  return {
    key: 'a',
    ctrlKey: false,
    shiftKey: false,
    altKey: false,
    metaKey: false,
    ...overrides,
  } as KeyboardEvent;
}

function fakeEl(tagName: string, isContentEditable = false): Element {
  return {
    tagName: tagName.toUpperCase(),
    isContentEditable,
  } as unknown as Element;
}

describe('isTextEntry', () => {
  it('returns true for input, textarea, select', () => {
    expect(isTextEntry(fakeEl('input'))).toBe(true);
    expect(isTextEntry(fakeEl('textarea'))).toBe(true);
    expect(isTextEntry(fakeEl('select'))).toBe(true);
  });

  it('returns true for contentEditable elements', () => {
    expect(isTextEntry(fakeEl('div', true))).toBe(true);
  });

  it('returns false for other elements', () => {
    expect(isTextEntry(fakeEl('div'))).toBe(false);
    expect(isTextEntry(fakeEl('button'))).toBe(false);
    expect(isTextEntry(null)).toBe(false);
  });
});

describe('eventToShortcut', () => {
  it('returns plain key when no modifiers', () => {
    expect(eventToShortcut(fakeKey({ key: 'F2' }))).toBe('F2');
    expect(eventToShortcut(fakeKey({ key: 'Escape' }))).toBe('Escape');
  });

  it('returns Ctrl+Backspace when only Ctrl held', () => {
    expect(eventToShortcut(fakeKey({ key: 'Backspace', ctrlKey: true }))).toBe('Ctrl+Backspace');
  });

  it('orders modifiers as Ctrl, Shift, Alt, Meta', () => {
    expect(eventToShortcut(fakeKey({ key: 'X', ctrlKey: true, shiftKey: true })))
      .toBe('Ctrl+Shift+X');
    expect(eventToShortcut(fakeKey({ key: 'X', ctrlKey: true, altKey: true, metaKey: true })))
      .toBe('Ctrl+Alt+Meta+X');
    expect(eventToShortcut(fakeKey({ key: 'X', shiftKey: true, altKey: true })))
      .toBe('Shift+Alt+X');
  });

  it('matches the shortcut map for F-keys', () => {
    expect(eventToShortcut(fakeKey({ key: 'F4' }))).toBe('F4');
    expect(eventToShortcut(fakeKey({ key: 'F9' }))).toBe('F9');
  });
});