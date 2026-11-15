import { useEffect, useRef, useState } from 'react';

import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';
import { useSaveConnection, type ConnectionInput, type ConnectionProfile } from '@/features/connections/api';
import { ApiError } from '@/lib/api-client';

import { FormField, inputClass } from './form-field';

type ConnectionFormProps = {
  /** The profile being edited, or undefined to add a new one. */
  profile?: ConnectionProfile | undefined;
  onDone: () => void;
  className?: string | undefined;
};

/**
 * Add or edit a connection. The token field is write-only: it starts empty, and leaving it empty
 * on edit keeps the saved token. Field errors come from the API and appear under each field.
 */
export function ConnectionForm({ profile, onDone, className }: ConnectionFormProps) {
  const save = useSaveConnection();
  const [name, setName] = useState(profile?.name ?? '');
  const [kind, setKind] = useState<ConnectionInput['kind']>(profile?.kind ?? 'Server');
  const [baseUrl, setBaseUrl] = useState(profile?.baseUrl ?? '');
  const [collections, setCollections] = useState(profile?.collections.join(', ') ?? '');
  const [authMode, setAuthMode] = useState<ConnectionInput['authMode']>(profile?.authMode ?? 'Pat');
  const [secret, setSecret] = useState('');
  const [clearSecret, setClearSecret] = useState(false);
  const [caPath, setCaPath] = useState(profile?.trustedCaBundlePath ?? '');
  const nameInput = useRef<HTMLInputElement>(null);

  // The form opens where the user clicked; focus (and with it the scroll position) moves into it.
  useEffect(() => {
    nameInput.current?.focus();
  }, []);

  const error = save.error instanceof ApiError ? save.error : undefined;
  const fieldErrors = error?.fieldErrors ?? {};
  const banner =
    save.error === null
      ? null
      : error?.status === 409
        ? 'This connection was changed by someone else after you opened it. Cancel and open it again.'
        : error !== undefined && Object.keys(error.fieldErrors).length > 0
          ? null
          : (error?.message ?? 'The connection could not be saved.');
  const hasSavedSecret = profile?.hasSecret ?? false;

  function submit() {
    const input: ConnectionInput = {
      name,
      kind,
      baseUrl,
      collections: collections
        .split(',')
        .map((collection) => collection.trim())
        .filter((collection) => collection.length > 0),
      apiVersion: '7.0',
      authMode,
      ...(authMode === 'Pat' && secret.length > 0 ? { secret } : {}),
      ...(clearSecret ? { clearSecret: true } : {}),
      ...(caPath.trim().length > 0 ? { trustedCaBundlePath: caPath.trim() } : {}),
      ...(profile === undefined ? {} : { version: profile.version }),
    };
    save.mutate({ ...(profile === undefined ? {} : { id: profile.id }), input }, { onSuccess: onDone });
  }

  return (
    <GlassCard className={className}>
      <form
        onSubmit={(event) => {
          event.preventDefault();
          submit();
        }}
        noValidate
        className="flex flex-col gap-5 p-6"
        aria-labelledby="connection-form-title"
      >
        <h2 id="connection-form-title" className="text-lg font-semibold">
          {profile === undefined ? 'Add connection' : `Edit ${profile.name}`}
        </h2>

        {banner === null ? null : (
          <p role="alert" className="rounded-lg border border-warning/50 px-4 py-3 text-sm">
            {banner}
          </p>
        )}

        <div className="grid gap-5 md:grid-cols-2">
          <FormField label="Name" errors={fieldErrors.name}>
            {(props) => (
              <input
                {...props}
                ref={nameInput}
                className={inputClass}
                value={name}
                maxLength={100}
                onChange={(e) => {
                  setName(e.target.value);
                }}
              />
            )}
          </FormField>
          <FormField label="Kind" errors={fieldErrors.kind}>
            {(props) => (
              <select
                {...props}
                className={inputClass}
                value={kind}
                onChange={(e) => {
                  setKind(e.target.value as ConnectionInput['kind']);
                }}
              >
                <option value="Server">Azure DevOps Server</option>
                <option value="Services">Azure DevOps Services</option>
              </select>
            )}
          </FormField>
          <FormField
            label="Base URL"
            hint="The server address including https and any path, such as ado.example.local/tfs. Plain http is accepted only for a local mock in Development."
            errors={fieldErrors.baseUrl}
            className="md:col-span-2"
          >
            {(props) => (
              <input
                {...props}
                className={inputClass}
                inputMode="url"
                value={baseUrl}
                onChange={(e) => {
                  setBaseUrl(e.target.value);
                }}
              />
            )}
          </FormField>
          <FormField
            label="Collections"
            hint="Separate several with commas."
            errors={fieldErrors.collections}
          >
            {(props) => (
              <input
                {...props}
                className={inputClass}
                value={collections}
                onChange={(e) => {
                  setCollections(e.target.value);
                }}
              />
            )}
          </FormField>
          <FormField
            label="Trusted CA bundle (optional)"
            hint="Full path to a PEM file for an internal CA."
            errors={fieldErrors.trustedCaBundlePath}
          >
            {(props) => (
              <input
                {...props}
                className={inputClass}
                value={caPath}
                onChange={(e) => {
                  setCaPath(e.target.value);
                }}
              />
            )}
          </FormField>
        </div>

        <fieldset className="flex flex-col gap-2">
          <legend className="mb-1 text-sm font-medium">Authentication</legend>
          <label className="flex items-center gap-2 text-sm">
            <input
              type="radio"
              name="authMode"
              value="Pat"
              checked={authMode === 'Pat'}
              onChange={() => {
                setAuthMode('Pat');
              }}
            />
            Use a personal access token
          </label>
          <label className="flex items-center gap-2 text-sm">
            <input
              type="radio"
              name="authMode"
              value="Integrated"
              checked={authMode === 'Integrated'}
              onChange={() => {
                setAuthMode('Integrated');
              }}
            />
            Use Windows integrated authentication (the app's own identity)
          </label>
          {fieldErrors.authMode === undefined ? null : (
            <p className="text-sm text-failure">{fieldErrors.authMode.join(' ')}</p>
          )}
        </fieldset>

        {authMode === 'Pat' ? (
          <div className="grid gap-3 md:grid-cols-2">
            <FormField
              label="Personal access token"
              hint="Stored encrypted. It is never shown again."
              errors={fieldErrors.secret}
            >
              {(props) => (
                <input
                  {...props}
                  type="password"
                  autoComplete="new-password"
                  className={inputClass}
                  value={secret}
                  placeholder={hasSavedSecret ? 'Leave blank to keep the saved token' : ''}
                  onChange={(e) => {
                    setSecret(e.target.value);
                  }}
                />
              )}
            </FormField>
            {hasSavedSecret ? (
              <label className="flex items-center gap-2 self-center text-sm">
                <input
                  type="checkbox"
                  checked={clearSecret}
                  onChange={(e) => {
                    setClearSecret(e.target.checked);
                  }}
                />
                Remove the saved token
              </label>
            ) : null}
          </div>
        ) : fieldErrors.secret === undefined ? null : (
          <p className="text-sm text-failure">{fieldErrors.secret.join(' ')}</p>
        )}

        <div className="flex gap-3">
          <Button type="submit" disabled={save.isPending}>
            {save.isPending ? 'Saving…' : 'Save connection'}
          </Button>
          <Button type="button" variant="ghost" onClick={onDone}>
            Cancel
          </Button>
        </div>
      </form>
    </GlassCard>
  );
}
