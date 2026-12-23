// W5 slice 5 (W5-05; UX-06): role names as people read them. The API keeps its role values (for example
// "BoutiqueOwner", inherited from the C4 baseline); the screen never shows the old product name.
const LABELS: Record<string, string> = {
  BoutiqueOwner: 'Owner',
  SuperAdmin: 'Super admin',
  StoreManager: 'Manager',
  Cashier: 'Cashier',
};

export const roleLabel = (role: string | null | undefined): string => (role ? LABELS[role] ?? role : '');
