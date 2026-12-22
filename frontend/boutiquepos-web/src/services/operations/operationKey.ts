// W4 slice 8 (UX-05): send a W4 posting with an operation ID (Idempotency-Key).
//   - The ID is kept for the same input until the server answers, so pressing again after a lost answer sends the
//     same ID and the server returns the first result instead of posting twice.
//   - A lost answer (no response, or a server error) is "uncertain": the caller shows "Check status" with the ID
//     and never a success. A clear refusal (4xx) forgets the ID, so a changed request gets a new one.
import axios from 'axios';

export class UncertainResult extends Error {
  readonly operationKey: string;
  constructor(operationKey: string) {
    super('The server did not confirm the result.');
    this.name = 'UncertainResult';
    this.operationKey = operationKey;
  }
}

export async function sendWithOperationKey<T>(storageKey: string, send: (key: string) => Promise<T>): Promise<T> {
  const stored = sessionStorage.getItem(storageKey);
  const key = stored && stored.length > 0 ? stored : crypto.randomUUID();
  if (!stored) sessionStorage.setItem(storageKey, key);
  try {
    const result = await send(key);
    sessionStorage.removeItem(storageKey);
    return result;
  } catch (error) {
    const status = axios.isAxiosError(error) ? error.response?.status : undefined;
    if (status !== undefined && status < 500) { sessionStorage.removeItem(storageKey); throw error; }
    if (axios.isAxiosError(error)) throw new UncertainResult(key);
    throw error;
  }
}

// The same input gives the same storage slot (and so the same operation ID until answered).
export const pendingSlot = (kind: string, input: unknown) => `p23.pending.${kind}.${JSON.stringify(input)}`;
