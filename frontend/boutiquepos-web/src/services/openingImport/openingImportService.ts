// W6-1a: opening data import (owner). Backend: OpeningImportController
//   POST /api/opening-import/preview   dry run, saves nothing
//   POST /api/opening-import/commit    imports the New rows of that preview; the operation ID replays a lost answer
import apiClient from '../../api/apiClient';
import type { OpeningImportKind, OpeningImportReceipt, OpeningPreview, OpeningRowInput } from '../../types/openingImport';
import { pendingSlot, sendWithOperationKey } from '../operations/operationKey';

export const openingImportService = {
  preview: async (kind: OpeningImportKind, rows: OpeningRowInput[]): Promise<OpeningPreview> =>
    (await apiClient.post<OpeningPreview>('/opening-import/preview', { kind, rows })).data,

  commit: (kind: OpeningImportKind, batchHash: string, fileName: string | null, rows: OpeningRowInput[]): Promise<OpeningImportReceipt> =>
    sendWithOperationKey(pendingSlot('openingImport', { kind, batchHash }), async (key) =>
      (await apiClient.post<OpeningImportReceipt>('/opening-import/commit', { kind, batchHash, fileName, rows }, { headers: { 'Idempotency-Key': key } })).data),
};
