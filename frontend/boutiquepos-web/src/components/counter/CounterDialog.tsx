// W5.1-1: the counter's dialog frame. Takes the focus when it opens (first field or button), Esc closes it,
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
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.45)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1100 }}>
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
        style={{ background: 'var(--rs-white)', color: 'var(--rs-neutral-900)', borderRadius: 'var(--rs-radius)', padding: '16px 20px', width, maxWidth: '96vw', maxHeight: '90vh', overflowY: 'auto' }}
      >
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '10px' }}>
          <h3 style={{ margin: 0, fontSize: '16px', color: 'var(--rs-neutral-900)' }}>{title}</h3>
          <button type="button" data-close onClick={onClose} style={{ background: 'none', border: 'none', cursor: 'pointer', fontSize: '12px', color: 'var(--rs-neutral-600)' }}>Esc · Close</button>
        </div>
        {children}
      </div>
    </div>
  );
}
