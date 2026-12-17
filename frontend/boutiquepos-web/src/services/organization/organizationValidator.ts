import type { OrganizationFormData, OrganizationKind } from '../../types/organization';

// Same rules as the backend (OrganizationRules.cs), to show a clear message before saving.
// The server checks everything again.
export function getOrganizationError(kind: OrganizationKind, form: OrganizationFormData): string | null {
  if (!form.name.trim()) return 'Enter a name.';

  if (kind === 'entity') {
    const gstin = form.gstin.trim().toUpperCase();
    if (gstin && !/^[0-9]{2}[A-Z0-9]{13}$/.test(gstin))
      return 'GSTIN must be 15 characters: 2 digits, then 13 letters or digits.';
    return null;
  }

  if (!/^[A-Z0-9-]{1,20}$/.test(form.code.trim().toUpperCase()))
    return "Code must be 1 to 20 characters: letters, digits or '-'.";
  return null;
}