// C3 - Catalog bulk import service.
// Backend: BoutiquePOS.API.Controllers.CatalogImportController
//   POST /api/catalog/import/preview  [RequireManager]
//   POST /api/catalog/import/commit   [RequireManager]  W5 slice 4: runs as a bulk job with a receipt
// W5 slice 4 (W5-04): the commit carries an operation ID, so a lost answer is sent again with the same ID and the
// server returns the first receipt (never imported twice). A lost answer becomes UncertainResult (never a success).

import apiClient from '../../api/apiClient';
import type {
  BulkJobDetail,
  BulkJobItem,
  ImportPreviewResponse,
  ImportCommitRequest,
  ImportCommitResponse,
  ImportRowInput,
} from '../../types/catalogImport';
import { pendingSlot, sendWithOperationKey } from '../operations/operationKey';

export const importService = {
  preview(rows: ImportRowInput[]) {
    return apiClient.post<ImportPreviewResponse>('/catalog/import/preview', { rows });
  },

  commit(request: ImportCommitRequest): Promise<ImportCommitResponse> {
    return sendWithOperationKey(pendingSlot('catalogImport', { id: request.previewBatchId, hash: request.batchHash, n: request.rows.length }), async (key) =>
      (await apiClient.post<ImportCommitResponse>('/catalog/import/commit', request, { headers: { 'Idempotency-Key': key } })).data);
  },
};

export const bulkJobsService = {
  list: async (): Promise<BulkJobItem[]> => (await apiClient.get<BulkJobItem[]>('/bulk-jobs', { params: { take: 50 } })).data,
  get: async (jobId: string): Promise<BulkJobDetail> => (await apiClient.get<BulkJobDetail>(`/bulk-jobs/${jobId}`)).data,
};
