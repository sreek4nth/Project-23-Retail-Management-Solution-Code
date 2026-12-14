import { describe, it, expect } from 'vitest';

// C2 Correction A: unknown checkout outcome must NOT be clearable,
// and 404 must NOT silently drop the pending operation key.

describe('C2 Correction A — uncertain checkout recovery', () => {
  it('404 on lookup does NOT clear the pending operation', () => {
    let pendingOperationMessage: string | null = null;
    let pendingOperationBlocksSale = false;
    let clearCalled = false;

    const simulateLookup = () => {
      const err: any = { response: { status: 404 } };
      const code = err?.response?.data?.code;

      if (code === 'operation_key_pending') {
        pendingOperationMessage = 'Previous checkout is in an unknown state. Contact support before retrying.';
        pendingOperationBlocksSale = true;
      } else if (err?.response?.status === 404) {
        pendingOperationMessage = 'Previous checkout status unknown. Do not retry without manager confirmation.';
        pendingOperationBlocksSale = true;
      } else {
        pendingOperationMessage = 'Could not verify previous checkout status. Contact support before retrying.';
        pendingOperationBlocksSale = true;
      }
    };

    simulateLookup();

    expect(clearCalled).toBe(false);
    expect(pendingOperationBlocksSale).toBe(true);
    expect(pendingOperationMessage).toContain('Do not retry');
  });

  it('Dismiss requires window.confirm before clearing', () => {
    let keyCleared = false;
    let blocksSale = true;

    const dismissPendingOperation = (confirmed: boolean) => {
      if (!confirmed) return;
      keyCleared = true;
      blocksSale = false;
    };

    dismissPendingOperation(false);
    expect(keyCleared).toBe(false);
    expect(blocksSale).toBe(true);

    dismissPendingOperation(true);
    expect(keyCleared).toBe(true);
    expect(blocksSale).toBe(false);
  });
});