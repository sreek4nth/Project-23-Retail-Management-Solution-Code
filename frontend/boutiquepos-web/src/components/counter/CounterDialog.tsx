// W5.1-1: the counter's dialog frame. P2: the window look of the design package. Takes the focus when it opens (first field or button), Esc closes it,
// and keys pressed inside stay inside (the counter's own keys are paused while a dialog is open).
import { useEffect, useRef, type ReactNode } from 'react';

interface Props {
  title: string;
  onClose: () => void;
  onKeyDown?: (e: React.KeyboardEvent<HTMLDivElement>) => void;
  width?: string;
  children: ReactNode;
  testId?: string;
}

export default function CounterDialog({ title, onClose, onKeyDown, width = '640px', children, testId }: Props) {
  const boxRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const first = boxRef.current?.querySelector<HTMLElement>('[data-autofocus], input, select, button:not([data-close])');
    first?.focus();
  }, []);
  return (
    <div className="rms-window-back" style={{ zIndex: 1100 }}>
      <div
        ref={boxRef}
        role="dialog"
        aria-modal="true"
        aria-label={title}
        data-testid={testId}
        onKeyDown={(e) => {
          if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); onClose(); return; }
          onKeyDown?.(e);
        }}
        className="rms-window"
        style={{ width, maxWidth: '96vw' }}
      >
        <div className="rms-window-head">
          <h3>{title}</h3>
          <button type="button" data-close className="ui-button is-text" onClick={onClose}>Esc · Close</button>
        </div>
        {children}
      </div>
    </div>
  );
}
