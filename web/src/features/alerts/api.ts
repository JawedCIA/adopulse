import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';

import { apiRequest } from '@/lib/api-client';

// Alerting (F-061).

export const alertStates = ['all', 'open', 'acknowledged', 'resolved'] as const;
export type AlertStateFilter = (typeof alertStates)[number];

const alertSchema = z.object({
  id: z.number(),
  condition: z.string(),
  rule: z.string(),
  subject: z.string(),
  summary: z.string(),
  state: z.enum(['open', 'acknowledged', 'resolved']),
  openedAt: z.string(),
  resolvedAt: z.string().nullable(),
  acknowledgedAt: z.string().nullable(),
  acknowledgedBy: z.string().nullable(),
  note: z.string().nullable(),
});

export const alertsSchema = z.object({
  connectionId: z.uuid(),
  days: z.number(),
  open: z.number(),
  acknowledged: z.number(),
  droppedLastDay: z.number(),
  alerts: z.array(alertSchema),
});

const ruleSchema = z.object({
  condition: z.string(),
  rule: z.string(),
  enabled: z.boolean(),
  threshold: z.number().nullable(),
  thresholdUnit: z.string().nullable(),
  inApp: z.boolean(),
  email: z.boolean(),
  webhook: z.boolean(),
  recipients: z.string().nullable(),
});

export const alertRulesSchema = z.object({
  connectionId: z.uuid(),
  version: z.string(),
  emailConfigured: z.boolean(),
  webhookConfigured: z.boolean(),
  rules: z.array(ruleSchema),
});

export const alertSettingsSchema = z.object({
  version: z.string(),
  smtpHost: z.string().nullable(),
  smtpPort: z.number(),
  smtpTls: z.string(),
  smtpFrom: z.string().nullable(),
  smtpUsername: z.string().nullable(),
  hasSmtpPassword: z.boolean(),
  webhookUrl: z.string().nullable(),
  hasWebhookSecret: z.boolean(),
  trustedCaBundlePath: z.string().nullable(),
});

export const alertTestResultSchema = z.object({ succeeded: z.boolean(), message: z.string() });

export type AlertItem = z.infer<typeof alertSchema>;
export type AlertsResponse = z.infer<typeof alertsSchema>;
export type AlertRule = z.infer<typeof ruleSchema>;
export type AlertRules = z.infer<typeof alertRulesSchema>;
export type AlertSettings = z.infer<typeof alertSettingsSchema>;

export type AlertSettingsChange = Omit<AlertSettings, 'hasSmtpPassword' | 'hasWebhookSecret'> & {
  smtpPassword: string | null;
  webhookSecret: string | null;
};

function withConnection(path: string, connectionId: string | undefined, extra: Record<string, string> = {}) {
  return `${path}?${new URLSearchParams({ connectionId: connectionId ?? '', ...extra }).toString()}`;
}

/** A connection's alerts (GET /api/alerts), read again every 30 seconds. */
export function useAlerts(connectionId: string | undefined, state: AlertStateFilter = 'all') {
  return useQuery({
    queryKey: ['alerts', connectionId, state],
    queryFn: ({ signal }) =>
      apiRequest(withConnection('/api/alerts', connectionId, state === 'all' ? {} : { state }), {
        schema: alertsSchema,
        signal,
      }),
    enabled: connectionId !== undefined,
    refetchInterval: 30_000,
    staleTime: 15_000,
    placeholderData: (previous) => previous,
  });
}

/** Acknowledges an open alert with an optional note (Operators and Admins). */
export function useAcknowledgeAlert(connectionId: string | undefined) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ id, note }: { id: number; note: string }) =>
      apiRequest(withConnection(`/api/alerts/${String(id)}/acknowledge`, connectionId), {
        method: 'POST',
        body: { note },
        schema: alertSchema,
      }),
    onSuccess: () => client.invalidateQueries({ queryKey: ['alerts'] }),
  });
}

/** A connection's alert rules (Admin only). */
export function useAlertRules(connectionId: string | undefined, enabled: boolean) {
  return useQuery({
    queryKey: ['alert-rules', connectionId],
    queryFn: ({ signal }) =>
      apiRequest(withConnection('/api/admin/alerts/rules', connectionId), {
        schema: alertRulesSchema,
        signal,
      }),
    enabled: connectionId !== undefined && enabled,
  });
}

export function useSaveAlertRules(connectionId: string | undefined) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({
      version,
      rules,
    }: {
      version: string;
      rules: Omit<AlertRule, 'rule' | 'thresholdUnit'>[];
    }) =>
      apiRequest(withConnection('/api/admin/alerts/rules', connectionId), {
        method: 'PUT',
        body: { version, rules },
        schema: alertRulesSchema,
      }),
    onSuccess: () => client.invalidateQueries({ queryKey: ['alert-rules'] }),
  });
}

/** Where alerts are sent (Admin only). */
export function useAlertSettings(enabled: boolean) {
  return useQuery({
    queryKey: ['alert-settings'],
    queryFn: ({ signal }) =>
      apiRequest('/api/admin/alerts/settings', { schema: alertSettingsSchema, signal }),
    enabled,
  });
}

export function useSaveAlertSettings() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (change: AlertSettingsChange) =>
      apiRequest('/api/admin/alerts/settings', { method: 'PUT', body: change, schema: alertSettingsSchema }),
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: ['alert-settings'] });
      await client.invalidateQueries({ queryKey: ['alert-rules'] });
    },
  });
}

/** Sends a test email or webhook notification and reports whether it went through. */
export function useTestAlertChannel(channel: 'email' | 'webhook') {
  return useMutation({
    mutationFn: (to: string) =>
      apiRequest(`/api/admin/alerts/test-${channel}`, {
        method: 'POST',
        body: channel === 'email' ? { to } : {},
        schema: alertTestResultSchema,
      }),
  });
}
