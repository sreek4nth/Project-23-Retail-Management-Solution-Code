// W1 slice 4d: matches /api/settings.
export type SettingLevel = 'Group' | 'LegalEntity' | 'Shop' | 'Counter' | 'User';

// One setting the system knows, with its rules (GET /api/settings/definitions).
export interface SettingDefinition {
  key: string;
  type: 'Boolean' | 'Integer' | 'Text' | 'Choice';
  allowedLevels: SettingLevel[];
  description: string;
  min: number | null;
  max: number | null;
  maxLength: number | null;
  options: string[] | null;
}

// The value in use now, and the level it comes from (GET /api/settings/effective).
export interface EffectiveSetting {
  key: string;
  value: string | null;
  source: SettingLevel | 'Platform';
}

// One choice in the "Change settings for" list.
export interface SettingScope {
  id: string;
  label: string;
  level: SettingLevel;
  scopeId: string;
  shopId?: string; // where to read the value in use now
  counterId?: string;
}