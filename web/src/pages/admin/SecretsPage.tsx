import { useState } from 'react';
import { api } from '../../api/client';
import type { SecretMetadata } from '../../api/types';
import { ErrorMessage, Field, Loading, PageHeader, formatUtc, useLoad } from '../../components/Common';

/**
 * Write-only connector secrets. Values are sent once over HTTPS, encrypted at rest and never returned; this page
 * only ever shows names, purposes and versions.
 */
export function SecretsPage() {
  const secrets = useLoad(() => api.get<SecretMetadata[]>('/api/secrets'), []);
  const [name, setName] = useState('');
  const [purpose, setPurpose] = useState('');
  const [value, setValue] = useState('');
  const [rotating, setRotating] = useState<SecretMetadata | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [message, setMessage] = useState<string | null>(null);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    setMessage(null);
    try {
      if (rotating) {
        await api.put(`/api/secrets/${rotating.id}`, {
          name: rotating.name,
          purpose: purpose || rotating.purpose,
          value,
        });
        setMessage(`Rotated ${rotating.name}.`);
      } else {
        await api.post('/api/secrets', { name, purpose, value });
        setMessage(`Stored ${name}.`);
      }
      setValue('');
      setName('');
      setPurpose('');
      setRotating(null);
      secrets.reload();
    } catch (err) {
      setError(err);
    } finally {
      // Never keep the value in memory longer than needed.
      setValue('');
    }
  }

  async function remove(s: SecretMetadata) {
    if (!window.confirm(`Delete the secret ${s.name}? Connectors that reference it stop working.`)) return;
    setError(null);
    try {
      await api.del(`/api/secrets/${s.id}`);
      secrets.reload();
    } catch (err) {
      setError(err);
    }
  }

  return (
    <>
      <PageHeader title="Secrets" />
      <p className="notice">
        Secrets such as connector API keys are write-only. They are encrypted at rest, never displayed again, and never
        written to logs or audit records.
      </p>
      <ErrorMessage error={error ?? secrets.error} />
      {message && <p role="status">{message}</p>}
      <form className="card form" onSubmit={submit} autoComplete="off">
        <h2>{rotating ? `Rotate ${rotating.name}` : 'Add a secret'}</h2>
        {!rotating && (
          <Field label="Name" name="secret-name" value={name} onChange={setName} required maxLength={100} />
        )}
        <Field
          label="Purpose"
          name="secret-purpose"
          value={purpose}
          onChange={setPurpose}
          required={!rotating}
          maxLength={200}
        />
        <Field
          label="Value (the API key itself)"
          name="secret-value"
          type="password"
          autoComplete="new-password"
          value={value}
          onChange={setValue}
          required
          maxLength={4000}
        />
        <p className="muted small" id="secret-value-help">
          <strong>Utelogy:</strong> paste the raw API key exactly as the U-Manage portal shows it after &ldquo;You will
          need this API Key for auth&rdquo;. Do <strong>not</strong> paste the &ldquo;Basic &hellip;&rdquo; Base64
          version: the connector adds &ldquo;Basic &rdquo; and the encoding itself.
        </p>
        {/^\s*basic\s/i.test(value) && (
          <p className="error" role="alert">
            This looks like the &ldquo;Basic &hellip;&rdquo; Authorization header, not the API key. Paste the raw API
            key instead, or the connector will refuse it.
          </p>
        )}
        <div className="inline">
          <button className="primary" type="submit">
            {rotating ? 'Rotate' : 'Store'}
          </button>
          {rotating && (
            <button type="button" onClick={() => setRotating(null)}>
              Cancel
            </button>
          )}
        </div>
      </form>
      {!secrets.data ? (
        <Loading />
      ) : secrets.data.length === 0 ? (
        <p className="muted">No secrets stored.</p>
      ) : (
        <table className="table">
          <thead>
            <tr>
              <th scope="col">Name</th>
              <th scope="col">Purpose</th>
              <th scope="col">Version</th>
              <th scope="col">Updated</th>
              <th scope="col">Actions</th>
            </tr>
          </thead>
          <tbody>
            {secrets.data.map((s) => (
              <tr key={s.id}>
                <td>{s.name}</td>
                <td>{s.purpose}</td>
                <td>{s.version}</td>
                <td>{formatUtc(s.updatedUtc)}</td>
                <td className="inline">
                  <button type="button" onClick={() => setRotating(s)}>
                    Rotate
                  </button>
                  <button type="button" onClick={() => void remove(s)}>
                    Delete
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}
