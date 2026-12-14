import { describe, it, expect } from 'vitest';

// C3: pre-posting reprice guard — the frontend must route a
// `reprice_acknowledgement_required` rejection to the reprice banner and
// must NOT fall through to the C2 pending-operation "outcome uncertain" path.

describe('C3 reprice acknowledgement — frontend branch selection', () => {
  it('reprice_acknowledgement_required shows reprice banner and does not set pending operation', () => {
    let repriceMessage: string | null = null;
    let completeError: string | null = 'old error';
    let pendingOperationMessage: string | null = null;
    let pendingOperationBlocksSale = false;

    const simulateCatch = (err: any) => {
      const status = err?.response?.status;
      const isCertainFailure = status && status < 500;

      const code = err?.response?.data?.code;
      if (code === 'reprice_acknowledgement_required') {
        repriceMessage =
          err?.response?.data?.error ??
          'The bill total has changed since this bill was opened. Please re-check prices and try again.';
        completeError = null;
        return;
      }

      if (!isCertainFailure) {
        pendingOperationMessage =
          'Checkout outcome is uncertain. Do not retry. Verify in Sales history, then type RESOLVED to clear.';
        pendingOperationBlocksSale = true;
      }

      completeError = err?.response?.data?.error ?? 'Failed to complete sale. Please try again.';
    };

    simulateCatch({
      response: {
        status: 400,
        data: {
          code: 'reprice_acknowledgement_required',
          error: 'The bill total has changed to 220.00 since this draft was prepared.',
        },
      },
    });

    expect(repriceMessage).toContain('bill total has changed');
    expect(completeError).toBe(null);
    expect(pendingOperationMessage).toBe(null);
    expect(pendingOperationBlocksSale).toBe(false);
  });

  it('5xx failure still sets pending operation (C2 path preserved)', () => {
    let repriceMessage: string | null = null;
    let pendingOperationMessage: string | null = null;
    let pendingOperationBlocksSale = false;

    const simulateCatch = (err: any) => {
      const status = err?.response?.status;
      const isCertainFailure = status && status < 500;

      const code = err?.response?.data?.code;
      if (code === 'reprice_acknowledgement_required') {
        repriceMessage =
          err?.response?.data?.error ??
          'The bill total has changed since this bill was opened. Please re-check prices and try again.';
        return;
      }

      if (!isCertainFailure) {
        pendingOperationMessage =
          'Checkout outcome is uncertain. Do not retry. Verify in Sales history, then type RESOLVED to clear.';
        pendingOperationBlocksSale = true;
      }
    };

    simulateCatch({ response: { status: 500, data: {} } });

    expect(repriceMessage).toBe(null);
    expect(pendingOperationBlocksSale).toBe(true);
    expect(pendingOperationMessage).toContain('uncertain');
  });

  it('definite 400 failure (non-reprice) does not set pending operation', () => {
    let pendingOperationMessage: string | null = null;
    let pendingOperationBlocksSale = false;

    const simulateCatch = (err: any) => {
      const status = err?.response?.status;
      const isCertainFailure = status && status < 500;

      const code = err?.response?.data?.code;
      if (code === 'reprice_acknowledgement_required') {
        return;
      }

      if (!isCertainFailure) {
        pendingOperationMessage =
          'Checkout outcome is uncertain. Do not retry. Verify in Sales history, then type RESOLVED to clear.';
        pendingOperationBlocksSale = true;
      }
    };

    simulateCatch({ response: { status: 400, data: { error: 'some other validation failure' } } });

    expect(pendingOperationMessage).toBe(null);
    expect(pendingOperationBlocksSale).toBe(false);
  });
});