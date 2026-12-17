import apiClient from '../../api/apiClient';
import type { EffectiveSetting, SettingDefinition, SettingScope } from '../../types/settings';

export const settingsService = {
  getDefinitions: () => apiClient.get<SettingDefinition[]>('/settings/definitions'),

  getEffective: (scope: SettingScope) =>
    apiClient.get<EffectiveSetting[]>('/settings/effective', {
      params: { shopId: scope.shopId, counterId: scope.counterId },
    }),

  // value null = clear, so the value from the wider level is used again.
  // Every user may change their own settings; all other levels are owner only.
  save: (key: string, scope: SettingScope, value: string | null) =>
    scope.level === 'User'
      ? apiClient.put(`/settings/me/${key}`, { value })
      : apiClient.put('/settings', { key, level: scope.level, scopeId: scope.scopeId, value }),
};