// C3 - Catalog bulk import service.
// Backend: BoutiquePOS.API.Controllers.CatalogImportController
//   POST /api/catalog/import/preview  [RequireManager]
//   POST /api/catalog/import/commit   [RequireManager]

import apiClient from '../../api/apiClient';
import type {
  ImportPreviewResponse,
  ImportCommitRequest,
  ImportCommitResponse,
  ImportRowInput,
} from '../../types/catalogImport';

export const importService = {
  preview(rows: ImportRowInput[]) {
    return apiClient.post<ImportPreviewResponse>('/catalog/import/preview', { rows });
  },

  commit(request: ImportCommitRequest) {
    return apiClient.post<ImportCommitResponse>('/catalog/import/commit', request);
  },
};