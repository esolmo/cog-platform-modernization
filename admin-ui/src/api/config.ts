import { apiClient } from './client';

export interface SystemConfigDto {
  id: number;
  key: string;
  /** "[ENCRYPTED]" for an encrypted setting: the service never sends its value. */
  value: string;
  category: string;
  description: string;
  isEncrypted: boolean;
  updatedAt: string;
}

export interface UpsertConfigRequest {
  key: string;
  /** Blank on an encrypted setting keeps its current value. */
  value: string;
  category: string;
  description: string;
  isEncrypted: boolean;
}

export interface AuditLogDto {
  id: number;
  userId: number;
  username: string;
  action: string;
  entityType: string;
  entityId: string;
  oldValues: string | null;
  newValues: string | null;
  ipAddress: string;
  occurredAt: string;
}

export interface AuditLogPagedResult {
  items: AuditLogDto[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

export const configApi = {
  list: () =>
    apiClient.get<SystemConfigDto[]>('/config').then((r) => r.data),

  upsert: (data: UpsertConfigRequest) =>
    apiClient.put<SystemConfigDto>('/config', data).then((r) => r.data),

  delete: (key: string) =>
    apiClient.delete(`/config/${encodeURIComponent(key)}`),

  auditLogs: (page: number, pageSize: number, action?: string) =>
    apiClient
      .get<AuditLogPagedResult>('/config/audit', { params: { page, pageSize, action: action || undefined } })
      .then((r) => r.data),
};
