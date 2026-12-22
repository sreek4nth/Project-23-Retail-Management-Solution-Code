// W3 slice 6: supplier reading templates and item aliases. Saving a template makes a new version.
import apiClient from '../../api/apiClient';
import type { SupplierDocument, SupplierDocumentTemplate, SupplierItemAlias, SupplierTemplateRules, TemplatePreview } from '../../types/supplierDocument';

export const supplierTemplateService = {
  list: async (supplierId?: string): Promise<SupplierDocumentTemplate[]> =>
    (await apiClient.get<SupplierDocumentTemplate[]>('/supplier-document-templates', { params: { supplierId: supplierId || undefined } })).data,
  versions: async (familyId: string): Promise<SupplierDocumentTemplate[]> =>
    (await apiClient.get<SupplierDocumentTemplate[]>('/supplier-document-templates', { params: { familyId } })).data,
  save: async (body: { familyId?: string; expectedVersion?: number; supplierId: string; name: string; rules: SupplierTemplateRules }): Promise<SupplierDocumentTemplate> =>
    (await apiClient.post<SupplierDocumentTemplate>('/supplier-document-templates', body)).data,
  setActive: async (familyId: string, isActive: boolean): Promise<SupplierDocumentTemplate> =>
    (await apiClient.post<SupplierDocumentTemplate>(`/supplier-document-templates/${familyId}/active`, { isActive })).data,
  tryOn: async (supplierId: string, documentId: string, rules: SupplierTemplateRules): Promise<TemplatePreview> =>
    (await apiClient.post<TemplatePreview>('/supplier-document-templates/try', { supplierId, documentId, rules })).data,
  readDocument: async (documentId: string, templateId?: string): Promise<SupplierDocument> =>
    (await apiClient.post<SupplierDocument>(`/supplier-documents/${documentId}/read`, { templateId: templateId || null })).data,

  aliases: async (supplierId: string): Promise<SupplierItemAlias[]> =>
    (await apiClient.get<SupplierItemAlias[]>('/supplier-item-aliases', { params: { supplierId } })).data,
  addAlias: async (supplierId: string, supplierItemText: string, productVariantId: string): Promise<SupplierItemAlias> =>
    (await apiClient.post<SupplierItemAlias>('/supplier-item-aliases', { supplierId, supplierItemText, productVariantId })).data,
  removeAlias: async (aliasId: string): Promise<void> => { await apiClient.delete(`/supplier-item-aliases/${aliasId}`); },
};

export const emptyRules = (): SupplierTemplateRules => ({
  matchText: '', billNumberPattern: '', billDatePattern: '', dateFormats: ['dd-MM-yyyy', 'dd/MM/yyyy', 'dd.MM.yyyy'],
  linePattern: '', billDiscountPattern: '', freightPattern: '', otherChargesPattern: '', roundingPattern: '', totalPattern: '',
});
