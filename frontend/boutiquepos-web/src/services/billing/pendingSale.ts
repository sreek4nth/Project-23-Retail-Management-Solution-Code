import apiClient from '../../api/apiClient';

// W5.1-0d (F-73): what became of a bill whose answer was lost. The server is asked by the bill's operation ID
// (GET /sales/by-idempotency-key/{key}):
//   - saved       the server has the bill (200): show its number; nothing more is sent for it;
//   - processing  the server has the ID but no result yet (409 operation_key_pending): check again shortly;
//   - not_saved   the server has no record of the ID (404): the bill was not saved. Sending it again is safe
//                 because it goes with the SAME operation ID - the server saves one bill per ID (server-side
//                 claim), so even a late first request cannot make a second bill;
//   - unknown     no answer or another refusal: nothing is decided; the sale stays blocked.
export type PendingSaleState =
  | { kind: 'saved'; invoiceNumber: string | null; saleId: string | null }
  | { kind: 'processing' }
  | { kind: 'not_saved' }
  | { kind: 'unknown'; reason: string };

const field = (data: unknown, name: string): string | null => {
  if (!data || typeof data !== 'object') return null;
  const hit = Object.entries(data as Record<string, unknown>).find(([k]) => k.toLowerCase() === name.toLowerCase());
  return hit && hit[1] != null ? String(hit[1]) : null;
};

export async function checkPendingSale(operationKey: string): Promise<PendingSaleState> {
  try {
    const res = await apiClient.get(`/sales/by-idempotency-key/${encodeURIComponent(operationKey)}`);
    return { kind: 'saved', invoiceNumber: field(res.data, 'invoiceNumber'), saleId: field(res.data, 'saleId') };
  } catch (err: any) {
    const status = err?.response?.status;
    const code = err?.response?.data?.code;
    if (code === 'operation_key_pending') return { kind: 'processing' };
    if (status === 404) return { kind: 'not_saved' };
    if (status === 403) return { kind: 'unknown', reason: 'This bill belongs to a shop you cannot see. Ask the owner to check it.' };
    return { kind: 'unknown', reason: 'Could not reach the server to check this bill.' };
  }
}

export function pendingSaleText(state: PendingSaleState): string {
  switch (state.kind) {
    case 'saved':
      return state.invoiceNumber
        ? `This bill was saved: invoice ${state.invoiceNumber}. Nothing more will be sent for it. Press "Start next bill".`
        : 'This bill was saved. Nothing more will be sent for it. Press "Start next bill".';
    case 'processing':
      return 'The server is still saving this bill. Do not start it again. Press "Check status" again in a moment.';
    case 'not_saved':
      return 'The server has no record of this bill: it was not saved. Complete Sale sends it again with the same operation ID, so it can be saved only once.';
    case 'unknown':
      return `Not known whether this bill was saved. ${state.reason} Press "Check status" again.`;
  }
}

export const UNCERTAIN_SALE_TEXT =
  'The answer was lost: it is not known whether this bill was saved. Press "Check status" before doing anything else.';
