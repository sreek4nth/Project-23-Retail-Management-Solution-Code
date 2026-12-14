// C3 DEC-05: keyboard shortcuts for the POS billing page.
// Pure hook - registers a keydown listener on window, ignores events that
// originate inside text-entry controls (so typing "F9" in a search box does
// not complete a sale), and dispatches by shortcut string.
//
// Shortcut format: [Modifier+]*Key
//   Modifiers: Ctrl, Shift, Alt, Meta
//   Key: KeyboardEvent.key (e.g. "F2", "F9", "Escape", "Backspace")
//   Example: "Ctrl+Backspace", "F2", "Escape"

import { useEffect } from 'react';

export type ShortcutHandler = (event: KeyboardEvent) => void;
export type ShortcutMap = Record<string, ShortcutHandler>;

// Returns true if the element is a text-entry control that should swallow keys.
export function isTextEntry(el: Element | null): boolean {
  if (!el) return false;
  const tag = el.tagName.toLowerCase();
  if (tag === 'input' || tag === 'textarea' || tag === 'select') return true;
  if ((el as HTMLElement).isContentEditable) return true;
  return false;
}

// Build the shortcut string from a KeyboardEvent - must match the map keys.
// Order of modifiers is fixed: Ctrl, Shift, Alt, Meta.
export function eventToShortcut(e: KeyboardEvent): string {
  const parts: string[] = [];
  if (e.ctrlKey) parts.push('Ctrl');
  if (e.shiftKey) parts.push('Shift');
  if (e.altKey) parts.push('Alt');
  if (e.metaKey) parts.push('Meta');
  parts.push(e.key);
  return parts.join('+');
}

export function useKeyboardShortcuts(shortcuts: ShortcutMap): void {
  useEffect(() => {
    const handler = (e: KeyboardEvent) => {
      const isEscape = e.key === 'Escape';
      if (!isEscape && isTextEntry(document.activeElement)) {
        return;
      }

      const shortcut = eventToShortcut(e);
      const fn = shortcuts[shortcut];
      if (!fn) return;

      if (e.key.startsWith('F') || isEscape) {
        e.preventDefault();
      }

      fn(e);
    };

    window.addEventListener('keydown', handler);
    return () => window.removeEventListener('keydown', handler);
  }, [shortcuts]);
}