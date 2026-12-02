import { BellRing, CircleCheck, Eye, Send, TriangleAlert } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';

import { PageHeader } from '@/app/page-header';
import { EmptyState } from '@/components/empty-state';
import { SortHeader } from '@/components/sort-header';
import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { durationSince } from '@/features/agents/format';
import { isAdmin, useCurrentUser } from '@/features/auth/current-user';
import { useSelectedConnection } from '@/features/connections/selected-connection';
import { ErrorPanel, Loading } from '@/features/ops/board-states';
import { ApiError } from '@/lib/api-client';
import { sortRows, useTableSort } from '@/lib/table-sort';
import { useSearchValue } from '@/lib/use-search-value';
import { cn } from '@/lib/utils';

import {
  alertStates,
  useAcknowledgeAlert,
  useAlertRules,
  useAlerts,
  useAlertSettings,
  useSaveAlertRules,
  useSaveAlertSettings,
  useTestAlertChannel,
  type AlertItem,
  type AlertRule,
  type AlertRules,
  type AlertSettings,
  type AlertStateFilter,
} from './api';

const title = 'Alerts';
const summary = 'Alerts raised from the health of agents, queues, pipelines, and deployments.';
const stateLabel: Record<AlertStateFilter, string> = {
  all: 'All',
  open: 'Open',
  acknowledged: 'Acknowledged',
  resolved: 'Resolved',
};

const fieldClass = 'h-9 rounded-md border border-control-border bg-surface px-2 text-sm';

/** Why a save failed, from the API's field errors when it sent them. */
function failure(error: unknown, fallback: string): string {
  if (error instanceof ApiError) {
    const first = Object.values(error.fieldErrors)[0]?.[0];
    if (first !== undefined) {
      return first;
    }
  }
  return fallback;
}

/**
 * Alerts (F-061) for the connection chosen in the header: open, acknowledged, and resolved alerts; Operators and
 * Admins acknowledge them; Admins set the rules and where alerts are sent. The state filter is kept in the address.
 */
export function AlertsPage() {
  const user = useCurrentUser();
  const admin = isAdmin(user.data);
  const operator = user.data?.roles.includes('Operator') ?? false;
  const { connections, current } = useSelectedConnection();
  const [stateValue, setState] = useSearchValue('state');
  const state: AlertStateFilter = (alertStates as readonly string[]).includes(stateValue)
    ? (stateValue as AlertStateFilter)
    : 'all';
  const alerts = useAlerts(current?.id, state);

  return (
    <div className="mx-auto min-w-0 max-w-6xl">
      <PageHeader title={title} summary={summary} />
      {render()}
    </div>
  );

  function render() {
    if (connections.isPending) {
      return <Loading label="Loading alerts" />;
    }
    if (connections.isError) {
      return (
        <ErrorPanel message="Connections could not be loaded." onRetry={() => void connections.refetch()} />
      );
    }
    if (current === undefined) {
      return (
        <EmptyState icon={BellRing} title="No Azure DevOps connection yet">
          {admin ? (
            <p>
              Alerts appear here once a connection is added.{' '}
              <Link to="/settings" className="font-medium text-accent underline-offset-4 hover:underline">
                Add a connection in Settings
              </Link>
            </p>
          ) : (
            <p>Ask an administrator to add a connection to Azure DevOps.</p>
          )}
        </EmptyState>
      );
    }
    return (
      <div className="flex min-w-0 flex-col gap-6">
        {alerts.isPending ? (
          <Loading label="Loading alerts" />
        ) : alerts.isError ? (
          <ErrorPanel message="Alerts could not be loaded." onRetry={() => void alerts.refetch()} />
        ) : (
          <>
            <div className="flex flex-wrap items-center gap-4">
              <div
                role="group"
                aria-label="Show"
                className="inline-flex rounded-md border border-control-border p-0.5"
              >
                {alertStates.map((option) => (
                  <button
                    key={option}
                    type="button"
                    aria-pressed={option === state}
                    onClick={() => {
                      setState(option === 'all' ? '' : option);
                    }}
                    className={cn(
                      'rounded px-3 py-1 text-sm',
                      option === state
                        ? 'bg-accent text-on-accent'
                        : 'text-muted-foreground hover:text-foreground',
                    )}
                  >
                    {stateLabel[option]}
                  </button>
                ))}
              </div>
              <p className="text-sm text-muted-foreground">
                {`${String(alerts.data.open)} open · ${String(alerts.data.acknowledged)} acknowledged`}
              </p>
            </div>
            {alerts.data.droppedLastDay > 0 ? (
              <p role="status" className="inline-flex items-center gap-2 text-sm">
                <TriangleAlert aria-hidden="true" className="size-4 text-warning" />
                {`${String(alerts.data.droppedLastDay)} notification${alerts.data.droppedLastDay === 1 ? ' was' : 's were'} dropped in the last day by the hourly limit.`}
              </p>
            ) : null}
            <AlertList
              alerts={alerts.data.alerts}
              state={state}
              connectionId={current.id}
              canAcknowledge={operator || admin}
            />
          </>
        )}
        {admin ? <RulesEditor connectionId={current.id} /> : null}
        {admin ? <Destinations /> : null}
      </div>
    );
  }
}

function StateIcon({ state }: { state: AlertItem['state'] }) {
  if (state === 'open') {
    return (
      <span className="relative mt-0.5 flex size-5 shrink-0">
        <span className="absolute inline-flex size-full rounded-full bg-warning opacity-40 motion-safe:animate-ping" />
        <BellRing aria-hidden="true" className="relative size-5 text-warning" />
      </span>
    );
  }
  return state === 'acknowledged' ? (
    <Eye aria-hidden="true" className="mt-0.5 size-5 shrink-0 text-muted-foreground" />
  ) : (
    <CircleCheck aria-hidden="true" className="mt-0.5 size-5 shrink-0 text-success" />
  );
}

function AlertList({
  alerts,
  state,
  connectionId,
  canAcknowledge,
}: {
  alerts: AlertItem[];
  state: AlertStateFilter;
  connectionId: string;
  canAcknowledge: boolean;
}) {
  if (alerts.length === 0) {
    return (
      <GlassCard>
        <p className="p-5 text-sm text-muted-foreground">
          {state === 'all'
            ? 'No alerts in the last 7 days. All quiet.'
            : `No ${stateLabel[state].toLowerCase()} alerts.`}
        </p>
      </GlassCard>
    );
  }
  return (
    <GlassCard className="min-w-0">
      <ul aria-label="Alerts" className="flex flex-col divide-y divide-glass-border">
        {alerts.map((alert) => (
          <AlertRow
            key={alert.id}
            alert={alert}
            connectionId={connectionId}
            canAcknowledge={canAcknowledge}
          />
        ))}
      </ul>
    </GlassCard>
  );
}

const stateWords: Record<AlertItem['state'], string> = {
  open: 'Open',
  acknowledged: 'Acknowledged',
  resolved: 'Resolved',
};

function AlertRow({
  alert,
  connectionId,
  canAcknowledge,
}: {
  alert: AlertItem;
  connectionId: string;
  canAcknowledge: boolean;
}) {
  const [acknowledging, setAcknowledging] = useState(false);
  const [note, setNote] = useState('');
  const acknowledge = useAcknowledgeAlert(connectionId);
  const changed = acknowledge.error instanceof ApiError && acknowledge.error.status === 409;
  return (
    <li className="flex min-w-0 items-start gap-3 p-4 text-sm">
      <StateIcon state={alert.state} />
      <div className="flex min-w-0 flex-1 flex-col gap-1">
        <p className="flex flex-wrap items-center gap-x-2">
          <span className="font-medium">{alert.subject}</span>
          <span className="text-muted-foreground">{`· ${alert.rule} · ${stateWords[alert.state]}`}</span>
        </p>
        <p>{alert.summary}</p>
        <p className="text-xs text-muted-foreground">
          {`Opened ${durationSince(alert.openedAt)} ago`}
          {alert.acknowledgedAt !== null
            ? ` · acknowledged by ${alert.acknowledgedBy ?? 'someone'} ${durationSince(alert.acknowledgedAt)} ago`
            : ''}
          {alert.resolvedAt !== null ? ` · resolved ${durationSince(alert.resolvedAt)} ago` : ''}
        </p>
        {alert.note !== null ? <p className="text-xs">{`Note: ${alert.note}`}</p> : null}
        {acknowledging ? (
          <form
            onSubmit={(event) => {
              event.preventDefault();
              acknowledge.mutate({ id: alert.id, note });
            }}
            className="mt-2 flex flex-col gap-2"
          >
            <label className="flex flex-col gap-1">
              <span>Note (optional)</span>
              <textarea
                value={note}
                maxLength={500}
                onChange={(event) => {
                  setNote(event.target.value);
                }}
                className="min-h-16 rounded-md border border-control-border bg-surface p-2 text-sm"
              />
            </label>
            <div className="flex gap-2">
              <Button type="submit" size="sm" disabled={acknowledge.isPending}>
                Acknowledge
              </Button>
              <Button
                type="button"
                size="sm"
                variant="outline"
                onClick={() => {
                  setAcknowledging(false);
                }}
              >
                Cancel
              </Button>
            </div>
            {acknowledge.isError ? (
              <p role="alert">
                {changed
                  ? 'This alert is no longer open. Reload to see its state.'
                  : 'The alert could not be acknowledged. Try again.'}
              </p>
            ) : null}
          </form>
        ) : null}
      </div>
      {alert.state === 'open' && canAcknowledge && !acknowledging ? (
        <Button
          size="sm"
          variant="outline"
          aria-label={`Acknowledge ${alert.subject}: ${alert.rule}`}
          onClick={() => {
            setAcknowledging(true);
          }}
        >
          Acknowledge
        </Button>
      ) : null}
    </li>
  );
}

/** Admins: one rule per condition, with its threshold and channels. */
function RulesEditor({ connectionId }: { connectionId: string }) {
  const rules = useAlertRules(connectionId, true);
  return (
    <GlassCard className="min-w-0">
      <section aria-label="Alert rules" className="flex min-w-0 flex-col gap-3 p-5">
        <h2 className="text-base font-semibold">Alert rules</h2>
        {rules.isPending ? (
          <Loading label="Loading alert rules" plain />
        ) : rules.isError ? (
          <ErrorPanel message="Alert rules could not be loaded." onRetry={() => void rules.refetch()} plain />
        ) : (
          <RulesForm key={rules.data.version} connectionId={connectionId} data={rules.data} />
        )}
      </section>
    </GlassCard>
  );
}

function RulesForm({ connectionId, data }: { connectionId: string; data: AlertRules }) {
  const [rules, setRules] = useState<AlertRule[]>(data.rules);
  const save = useSaveAlertRules(connectionId);
  const conflict = save.error instanceof ApiError && save.error.status === 409;
  const change = (condition: string, patch: Partial<AlertRule>) => {
    setRules(rules.map((rule) => (rule.condition === condition ? { ...rule, ...patch } : rule)));
  };
  // Sorted by the rule's name only: the other columns are the inputs being edited, and a row must not move
  // away while it is being changed (F-080).
  const { sort, toggle, ariaSort } = useTableSort('alert-rules', ['rule']);
  const shown = sortRows(rules, sort, (rule) => rule.rule);
  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        save.mutate({
          version: data.version,
          rules: rules.map(({ condition, enabled, threshold, inApp, email, webhook, recipients }) => ({
            condition,
            enabled,
            threshold,
            inApp,
            email,
            webhook,
            recipients: recipients === '' ? null : recipients,
          })),
        });
      }}
      className="flex flex-col gap-3"
    >
      {!data.emailConfigured || !data.webhookConfigured ? (
        <p className="text-xs text-muted-foreground">
          {[!data.emailConfigured ? 'Email' : null, !data.webhookConfigured ? 'The webhook' : null]
            .filter(Boolean)
            .join(' and ')}{' '}
          not set up yet: set where alerts go below. Rules can still choose them.
        </p>
      ) : null}
      <div className="overflow-x-auto">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">Alert rules</caption>
          <thead>
            <tr className="border-b border-glass-border">
              <SortHeader
                sorted={ariaSort('rule')}
                onToggle={() => {
                  toggle('rule');
                }}
                className="px-2"
              >
                Rule
              </SortHeader>
              {['On', 'Threshold', 'In-app', 'Email', 'Webhook', 'Email recipients'].map((heading) => (
                <th key={heading} scope="col" className="px-2 py-2 font-medium text-muted-foreground">
                  {heading}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {shown.map((rule) => (
              <tr key={rule.condition} className="border-b border-glass-border last:border-0">
                <th scope="row" className="px-2 py-2 font-medium">
                  {rule.rule}
                </th>
                <td className="px-2 py-2">
                  <input
                    type="checkbox"
                    aria-label={`${rule.rule}: on`}
                    checked={rule.enabled}
                    onChange={(event) => {
                      change(rule.condition, { enabled: event.target.checked });
                    }}
                    className="size-4 accent-(--ap-accent)"
                  />
                </td>
                <td className="px-2 py-2">
                  {rule.thresholdUnit === null ? (
                    <span className="text-muted-foreground">–</span>
                  ) : (
                    <span className="inline-flex items-center gap-1">
                      <input
                        type="number"
                        min={1}
                        aria-label={`${rule.rule}: threshold in ${rule.thresholdUnit}`}
                        value={rule.threshold ?? ''}
                        onChange={(event) => {
                          change(rule.condition, {
                            threshold: event.target.value === '' ? null : Number(event.target.value),
                          });
                        }}
                        className={cn(fieldClass, 'w-20')}
                      />
                      <span className="text-xs text-muted-foreground">{rule.thresholdUnit}</span>
                    </span>
                  )}
                </td>
                {(['inApp', 'email', 'webhook'] as const).map((channel) => (
                  <td key={channel} className="px-2 py-2">
                    <input
                      type="checkbox"
                      aria-label={`${rule.rule}: ${channel === 'inApp' ? 'in-app' : channel}`}
                      checked={rule[channel]}
                      onChange={(event) => {
                        change(rule.condition, { [channel]: event.target.checked });
                      }}
                      className="size-4 accent-(--ap-accent)"
                    />
                  </td>
                ))}
                <td className="px-2 py-2">
                  <input
                    aria-label={`${rule.rule}: email recipients`}
                    placeholder="ops@example.local, …"
                    value={rule.recipients ?? ''}
                    onChange={(event) => {
                      change(rule.condition, { recipients: event.target.value });
                    }}
                    className={cn(fieldClass, 'w-56')}
                  />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <SaveRow
        pending={save.isPending}
        saved={save.isSuccess}
        error={
          save.isError
            ? conflict
              ? 'The rules were changed by someone else since you loaded them. Reload the page to see the change.'
              : failure(save.error, 'The rules could not be saved. Try again.')
            : null
        }
      />
    </form>
  );
}

function SaveRow({ pending, saved, error }: { pending: boolean; saved: boolean; error: string | null }) {
  return (
    <div className="flex flex-wrap items-center gap-3">
      <Button type="submit" size="sm" disabled={pending}>
        Save
      </Button>
      {saved ? (
        <span className="inline-flex items-center gap-1 text-sm text-success">
          <CircleCheck aria-hidden="true" className="size-4" />
          Saved.
        </span>
      ) : null}
      {error !== null ? (
        <span role="alert" className="inline-flex items-center gap-1 text-sm">
          <TriangleAlert aria-hidden="true" className="size-4 text-warning" />
          {error}
        </span>
      ) : null}
    </div>
  );
}

/** Admins: where alerts go (one SMTP relay and one webhook for the app), and the test buttons. */
function Destinations() {
  const settings = useAlertSettings(true);
  return (
    <GlassCard className="min-w-0">
      <section aria-label="Where alerts go" className="flex min-w-0 flex-col gap-3 p-5">
        <div className="flex flex-col gap-1">
          <h2 className="text-base font-semibold">Where alerts go</h2>
          <p className="text-sm text-muted-foreground">
            One mail relay and one webhook for every connection. Mail always uses TLS; the webhook must be
            https. Saved secrets are never shown again.
          </p>
        </div>
        {settings.isPending ? (
          <Loading label="Loading alert settings" plain />
        ) : settings.isError ? (
          <ErrorPanel
            message="Alert settings could not be loaded."
            onRetry={() => void settings.refetch()}
            plain
          />
        ) : (
          <>
            <DestinationsForm key={settings.data.version} data={settings.data} />
            <TestButtons />
          </>
        )}
      </section>
    </GlassCard>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="flex flex-col gap-1 text-sm">
      <span>{label}</span>
      {children}
    </label>
  );
}

function DestinationsForm({ data }: { data: AlertSettings }) {
  const [form, setForm] = useState({
    smtpHost: data.smtpHost ?? '',
    smtpPort: String(data.smtpPort),
    smtpTls: data.smtpTls,
    smtpFrom: data.smtpFrom ?? '',
    smtpUsername: data.smtpUsername ?? '',
    smtpPassword: '',
    clearPassword: false,
    webhookUrl: data.webhookUrl ?? '',
    webhookSecret: '',
    clearSecret: false,
    trustedCaBundlePath: data.trustedCaBundlePath ?? '',
  });
  const save = useSaveAlertSettings();
  const conflict = save.error instanceof ApiError && save.error.status === 409;
  const set = (patch: Partial<typeof form>) => {
    setForm({ ...form, ...patch });
  };
  const text = (key: keyof typeof form, label: string, type = 'text', placeholder?: string) => (
    <Field label={label}>
      <input
        type={type}
        value={String(form[key])}
        placeholder={placeholder}
        autoComplete="off"
        onChange={(event) => {
          set({ [key]: event.target.value });
        }}
        className={cn(fieldClass, 'w-full')}
      />
    </Field>
  );
  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        save.mutate({
          version: data.version,
          smtpHost: form.smtpHost,
          smtpPort: Number(form.smtpPort),
          smtpTls: form.smtpTls,
          smtpFrom: form.smtpFrom,
          smtpUsername: form.smtpUsername,
          smtpPassword: form.clearPassword ? '' : form.smtpPassword === '' ? null : form.smtpPassword,
          webhookUrl: form.webhookUrl,
          webhookSecret: form.clearSecret ? '' : form.webhookSecret === '' ? null : form.webhookSecret,
          trustedCaBundlePath: form.trustedCaBundlePath,
        });
      }}
      className="flex flex-col gap-4"
    >
      <fieldset className="grid grid-cols-1 gap-3 md:grid-cols-3">
        <legend className="mb-2 text-sm font-medium">Email (SMTP)</legend>
        {text('smtpHost', 'Mail server', 'text', 'mail.example.local')}
        {text('smtpPort', 'Port', 'number')}
        <Field label="TLS">
          <select
            value={form.smtpTls}
            onChange={(event) => {
              set({ smtpTls: event.target.value });
            }}
            className={fieldClass}
          >
            <option value="startTls">STARTTLS (usually port 587)</option>
            <option value="implicit">Implicit TLS (usually port 465)</option>
          </select>
        </Field>
        {text('smtpFrom', 'Sender address', 'email', 'adopulse@example.local')}
        {text('smtpUsername', 'User name (optional)')}
        <div className="flex flex-col gap-1">
          {text(
            'smtpPassword',
            'Password',
            'password',
            data.hasSmtpPassword ? 'Saved; leave empty to keep' : '',
          )}
          {data.hasSmtpPassword ? (
            <label className="inline-flex items-center gap-2 text-xs">
              <input
                type="checkbox"
                checked={form.clearPassword}
                onChange={(event) => {
                  set({ clearPassword: event.target.checked });
                }}
              />
              Clear the saved password
            </label>
          ) : null}
        </div>
      </fieldset>
      <fieldset className="grid grid-cols-1 gap-3 md:grid-cols-2">
        <legend className="mb-2 text-sm font-medium">Webhook</legend>
        {text('webhookUrl', 'Webhook URL (https)', 'url', 'The https address of your internal receiver')}
        <div className="flex flex-col gap-1">
          {text(
            'webhookSecret',
            'Secret header value',
            'password',
            data.hasWebhookSecret ? 'Saved; leave empty to keep' : '',
          )}
          {data.hasWebhookSecret ? (
            <label className="inline-flex items-center gap-2 text-xs">
              <input
                type="checkbox"
                checked={form.clearSecret}
                onChange={(event) => {
                  set({ clearSecret: event.target.checked });
                }}
              />
              Clear the saved secret
            </label>
          ) : null}
        </div>
      </fieldset>
      {text('trustedCaBundlePath', 'Internal CA bundle (PEM path, optional)')}
      <SaveRow
        pending={save.isPending}
        saved={save.isSuccess}
        error={
          save.isError
            ? conflict
              ? 'The settings were changed by someone else since you loaded them. Reload the page to see the change.'
              : failure(save.error, 'The settings could not be saved. Try again.')
            : null
        }
      />
    </form>
  );
}

function TestButtons() {
  const [to, setTo] = useState('');
  const email = useTestAlertChannel('email');
  const webhook = useTestAlertChannel('webhook');
  const result = (test: typeof email) =>
    test.data !== undefined ? (
      <span role="status" className="inline-flex items-center gap-1 text-sm">
        {test.data.succeeded ? (
          <CircleCheck aria-hidden="true" className="size-4 text-success" />
        ) : (
          <TriangleAlert aria-hidden="true" className="size-4 text-warning" />
        )}
        {test.data.message}
      </span>
    ) : test.isError ? (
      <span role="alert" className="text-sm">
        {failure(test.error, 'The test could not be run. Try again.')}
      </span>
    ) : null;
  return (
    <div className="flex flex-col gap-3 border-t border-glass-border pt-4">
      <div className="flex flex-wrap items-end gap-3">
        <Field label="Send a test email to">
          <input
            type="email"
            value={to}
            onChange={(event) => {
              setTo(event.target.value);
            }}
            className={cn(fieldClass, 'w-64')}
          />
        </Field>
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={email.isPending}
          onClick={() => {
            email.mutate(to);
          }}
        >
          <Send aria-hidden="true" className="size-4" />
          Send test email
        </Button>
        {result(email)}
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={webhook.isPending}
          onClick={() => {
            webhook.mutate('');
          }}
        >
          <Send aria-hidden="true" className="size-4" />
          Send test webhook
        </Button>
        {result(webhook)}
      </div>
    </div>
  );
}
