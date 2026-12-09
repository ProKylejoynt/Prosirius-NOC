import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { api } from '../../api/client';
import type {
  ConnectionTestResult,
  Customer,
  CustomerMapping,
  DiscoveredTenant,
  DiscoveryRun,
  IntegrationInstance,
  IntegrationType,
  JobExecution,
  Paged,
  SecretMetadata,
} from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { ErrorMessage, Loading, PageHeader, StatusBadge, formatUtc, humanise, useLoad } from '../../components/Common';

interface ParsedSettings {
  baseUrl?: string;
  selectedFields?: string[];
}

function parseSettings(json: string): ParsedSettings {
  try {
    return JSON.parse(json) as ParsedSettings;
  } catch {
    return {};
  }
}

/** One connector instance: settings, credential reference, connection test, account mappings, reviewed discovery and job history. */
export function IntegrationDetailPage() {
  const { id = '' } = useParams();
  const { can } = useAuth();
  const manage = can('IntegrationsManage');
  const instances = useLoad(() => api.get<IntegrationInstance[]>('/api/integrations/instances'), []);
  const types = useLoad(() => api.get<IntegrationType[]>('/api/integrations/types'), []);
  const mappings = useLoad(() => api.get<CustomerMapping[]>(`/api/integrations/instances/${id}/mappings`), [id]);
  const jobs = useLoad(() => api.get<JobExecution[]>(`/api/integrations/instances/${id}/jobs`), [id]);
  const [selectedMapping, setSelectedMapping] = useState<string | null>(null);

  const instance = instances.data?.find((i) => i.id === id);
  const type = types.data?.find((t) => t.key === instance?.typeKey);
  if (instances.error) return <ErrorMessage error={instances.error} />;
  if (!instances.data || !types.data) return <Loading />;
  if (!instance || !type) return <p className="error">Integration instance not found.</p>;

  const reloadAll = () => {
    instances.reload();
    mappings.reload();
    jobs.reload();
  };

  return (
    <>
      <PageHeader title={instance.name}>
        <Link to="/admin/integrations">All integrations</Link>
      </PageHeader>
      <section className="card">
        <p>
          <StatusBadge state={instance.healthState} /> {type.displayName} · {humanise(type.implementationStatus)}
        </p>
        <p>{instance.statusMessage}</p>
        {instance.lastErrorSummary && <p className="error">{instance.lastErrorSummary}</p>}
        <p className="muted small">
          Last success: {formatUtc(instance.lastSuccessUtc)} · last attempt: {formatUtc(instance.lastAttemptUtc)} ·
          consecutive failures: {instance.consecutiveFailureCount} · next poll:{' '}
          {instance.isEnabled ? formatUtc(instance.nextRunUtc) : 'not scheduled (disabled)'}
        </p>
        {type.implementationStatus !== 'LiveVerified' && (
          <p className="notice small">
            This connector is built from the vendor documentation recorded in <code>{type.evidenceDocument}</code> and
            has not yet been verified against a live account. Results are labelled with their source and sync time.
          </p>
        )}
      </section>
      {manage ? (
        <InstanceSettingsForm instance={instance} type={type} onSaved={reloadAll} />
      ) : (
        <p className="muted">Changing this instance requires the IntegrationsManage permission.</p>
      )}
      {manage && <AccountMapper instanceId={id} onMapped={mappings.reload} />}
      <h2>Customer mappings</h2>
      <ErrorMessage error={mappings.error} />
      {mappings.data && mappings.data.length === 0 && (
        <p className="muted">No customer is mapped. Polling does nothing until a mapping is verified.</p>
      )}
      {mappings.data && mappings.data.length > 0 && (
        <MappingTable
          mappings={mappings.data}
          manage={manage}
          minimum={type.minimumPollingIntervalSeconds}
          onChanged={reloadAll}
          onReview={setSelectedMapping}
        />
      )}
      {selectedMapping && (
        <DiscoveryReview
          key={selectedMapping}
          mappingId={selectedMapping}
          manage={manage}
          onApplied={reloadAll}
          onClose={() => setSelectedMapping(null)}
        />
      )}
      <h2>Recent polls</h2>
      <ErrorMessage error={jobs.error} />
      {jobs.data && jobs.data.length === 0 && <p className="muted">No polls have run.</p>}
      {jobs.data && jobs.data.length > 0 && (
        <table className="table compact">
          <thead>
            <tr>
              <th scope="col">Started</th>
              <th scope="col">Finished</th>
              <th scope="col">Outcome</th>
              <th scope="col">Summary</th>
            </tr>
          </thead>
          <tbody>
            {jobs.data.map((j) => (
              <tr key={j.id}>
                <td>{formatUtc(j.startedUtc)}</td>
                <td>{formatUtc(j.finishedUtc)}</td>
                <td>
                  <StatusBadge
                    state={j.outcome === 'Succeeded' ? 'Success' : j.outcome === 'Failed' ? 'Failure' : j.outcome}
                    label={j.outcome}
                  />
                </td>
                <td className="small">{j.summary}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}

function InstanceSettingsForm({
  instance,
  type,
  onSaved,
}: {
  instance: IntegrationInstance;
  type: IntegrationType;
  onSaved: () => void;
}) {
  const { can } = useAuth();
  const initial = parseSettings(instance.settingsJson);
  const secrets = useLoad(
    () => (can('SecretsManage') ? api.get<SecretMetadata[]>('/api/secrets') : Promise.resolve([] as SecretMetadata[])),
    [],
  );
  const [name, setName] = useState(instance.name);
  const [enabled, setEnabled] = useState(instance.isEnabled);
  const [secretId, setSecretId] = useState(instance.credentialSecretId ?? '');
  const [baseUrl, setBaseUrl] = useState(initial.baseUrl ?? '');
  const [fields, setFields] = useState<string[]>(initial.selectedFields ?? []);
  const [interval, setInterval] = useState(instance.pollingIntervalSeconds?.toString() ?? '');
  const [error, setError] = useState<unknown>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [test, setTest] = useState<ConnectionTestResult | null>(null);
  const [busy, setBusy] = useState(false);

  async function save(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    setMessage(null);
    try {
      const settings: ParsedSettings = { selectedFields: fields };
      if (baseUrl.trim()) settings.baseUrl = baseUrl.trim();
      await api.put(`/api/integrations/instances/${instance.id}`, {
        typeKey: instance.typeKey,
        name,
        isEnabled: enabled,
        credentialSecretId: secretId || null,
        pollingIntervalSeconds: interval ? Number(interval) : null,
        settings,
      });
      setMessage('Saved.');
      onSaved();
    } catch (err) {
      setError(err);
    }
  }

  async function runTest() {
    setError(null);
    setTest(null);
    setBusy(true);
    try {
      setTest(await api.post<ConnectionTestResult>(`/api/integrations/instances/${instance.id}/test`));
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  const fieldOptions = type.fields ?? [];
  return (
    <form className="card form" onSubmit={save}>
      <h2>Settings</h2>
      <label className="field">
        <span>Instance name *</span>
        <input value={name} required maxLength={200} onChange={(e) => setName(e.target.value)} />
      </label>
      <label className="field">
        <span>Base URL</span>
        <input
          value={baseUrl}
          type="url"
          placeholder="Leave empty for the documented default"
          onChange={(e) => setBaseUrl(e.target.value)}
        />
      </label>
      <label className="field">
        <span>API key (stored secret)</span>
        {can('SecretsManage') ? (
          <select value={secretId} onChange={(e) => setSecretId(e.target.value)}>
            <option value="">— none —</option>
            {secrets.data?.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name} (v{s.version})
              </option>
            ))}
          </select>
        ) : (
          <span className="muted">{instance.hasCredential ? 'A stored secret is referenced.' : 'No credential.'}</span>
        )}
      </label>
      <p className="muted small">
        Store the key on the <Link to="/admin/secrets">Secrets</Link> page first, then select it here. Store the raw API
        key, not the &ldquo;Basic &hellip;&rdquo; Base64 version. Keys are encrypted at rest and never shown again.
      </p>
      <label className="field">
        <span>Polling interval (seconds)</span>
        <input
          type="number"
          min={type.minimumPollingIntervalSeconds ?? 60}
          value={interval}
          placeholder="Application default"
          onChange={(e) => setInterval(e.target.value)}
        />
      </label>
      {type.minimumPollingIntervalSeconds && (
        <p className="muted small">Minimum for this connector: {type.minimumPollingIntervalSeconds} s.</p>
      )}
      {fieldOptions.length > 0 && (
        <fieldset>
          <legend>Extra source fields to store (documented fields only)</legend>
          {fieldOptions.map((f) => (
            <label key={f.key} className="checkbox" title={f.evidence}>
              <input
                type="checkbox"
                checked={fields.includes(f.key)}
                onChange={(e) =>
                  setFields((current) => (e.target.checked ? [...current, f.key] : current.filter((k) => k !== f.key)))
                }
              />{' '}
              {f.displayName} <span className="muted small">({f.appliesTo})</span>
            </label>
          ))}
        </fieldset>
      )}
      <label className="checkbox">
        <input type="checkbox" checked={enabled} onChange={(e) => setEnabled(e.target.checked)} /> Enabled (scheduled
        polling)
      </label>
      <ErrorMessage error={error} />
      {message && <p role="status">{message}</p>}
      {test && (
        <p role="status">
          <StatusBadge state={test.succeeded ? 'Success' : 'Failure'} label={test.succeeded ? 'Connected' : 'Failed'} />{' '}
          {test.summary}
        </p>
      )}
      <div className="inline">
        <button className="primary" type="submit">
          Save
        </button>
        <button type="button" disabled={busy || !instance.hasCredential} onClick={() => void runTest()}>
          {busy ? 'Testing…' : 'Test connection'}
        </button>
      </div>
      {!instance.hasCredential && <p className="muted small">Save a stored API key before testing the connection.</p>}
    </form>
  );
}

function AccountMapper({ instanceId, onMapped }: { instanceId: string; onMapped: () => void }) {
  const customers = useLoad(() => api.get<Paged<Customer>>('/api/customers?pageSize=200'), []);
  const [tenants, setTenants] = useState<DiscoveredTenant[] | null>(null);
  const [choice, setChoice] = useState<Record<string, string>>({});
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function find() {
    setError(null);
    setBusy(true);
    try {
      setTenants(await api.get<DiscoveredTenant[]>(`/api/integrations/instances/${instanceId}/tenants`));
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  async function map(tenant: DiscoveredTenant) {
    setError(null);
    try {
      await api.post(`/api/integrations/instances/${instanceId}/mappings`, {
        customerId: choice[tenant.sourceTenantId],
        sourceTenantReference: tenant.sourceTenantId,
        sourceTenantDisplayName: tenant.displayName,
      });
      await find();
      onMapped();
    } catch (err) {
      setError(err);
    }
  }

  return (
    <section className="card">
      <h2>Source accounts</h2>
      <p className="muted small">
        Lists the accounts the stored key can read. Each account is mapped to exactly one customer and must then be
        verified before anything is discovered or polled.
      </p>
      <button type="button" disabled={busy} onClick={() => void find()}>
        {busy ? 'Reading…' : 'Find accounts'}
      </button>
      <ErrorMessage error={error ?? customers.error} />
      {tenants && tenants.length === 0 && <p className="muted">The source returned no accounts.</p>}
      {tenants && tenants.length > 0 && (
        <table className="table compact">
          <thead>
            <tr>
              <th scope="col">Account</th>
              <th scope="col">Customer</th>
            </tr>
          </thead>
          <tbody>
            {tenants.map((t) => (
              <tr key={t.sourceTenantId}>
                <td>
                  <code>{t.sourceTenantId}</code> {t.displayName !== t.sourceTenantId && t.displayName}
                </td>
                <td>
                  {t.mappingId ? (
                    <span className="muted">Mapped</span>
                  ) : (
                    <div className="inline">
                      <label className="sr-only" htmlFor={`map-${t.sourceTenantId}`}>
                        Customer for {t.sourceTenantId}
                      </label>
                      <select
                        id={`map-${t.sourceTenantId}`}
                        value={choice[t.sourceTenantId] ?? ''}
                        onChange={(e) => setChoice((c) => ({ ...c, [t.sourceTenantId]: e.target.value }))}
                      >
                        <option value="">Choose customer…</option>
                        {customers.data?.items.map((c) => (
                          <option key={c.id} value={c.id}>
                            {c.name} ({c.code})
                          </option>
                        ))}
                      </select>
                      <button type="button" disabled={!choice[t.sourceTenantId]} onClick={() => void map(t)}>
                        Map
                      </button>
                    </div>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

function MappingTable({
  mappings,
  manage,
  minimum,
  onChanged,
  onReview,
}: {
  mappings: CustomerMapping[];
  manage: boolean;
  minimum: number | null;
  onChanged: () => void;
  onReview: (mappingId: string) => void;
}) {
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState<string | null>(null);

  async function act(key: string, action: () => Promise<unknown>) {
    setError(null);
    setBusy(key);
    try {
      await action();
      onChanged();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(null);
    }
  }

  return (
    <>
      <ErrorMessage error={error} />
      <table className="table">
        <thead>
          <tr>
            <th scope="col">Customer</th>
            <th scope="col">Source account</th>
            <th scope="col">Verified</th>
            <th scope="col">Polling</th>
            <th scope="col">Records</th>
            <th scope="col">Actions</th>
          </tr>
        </thead>
        <tbody>
          {mappings.map((m) => (
            <tr key={m.id}>
              <td>{m.customerName}</td>
              <td>
                <code>{m.sourceTenantReference}</code>
              </td>
              <td>
                {m.isVerified ? (
                  <StatusBadge state="Success" label={`Verified ${formatUtc(m.verifiedUtc)}`} />
                ) : (
                  <StatusBadge state="Warning" label="Not verified" />
                )}
              </td>
              <td>
                {manage ? (
                  <PollingOverride
                    value={m.pollingIntervalSeconds}
                    minimum={minimum}
                    label={`Polling override for ${m.customerName}`}
                    onSave={(seconds) =>
                      act(m.id, () =>
                        api.put(`/api/integrations/mappings/${m.id}`, { pollingIntervalSeconds: seconds }),
                      )
                    }
                  />
                ) : m.pollingIntervalSeconds ? (
                  `${m.pollingIntervalSeconds}s`
                ) : (
                  'Instance default'
                )}
              </td>
              <td>{m.monitoringRecords}</td>
              <td className="inline">
                {manage && !m.isVerified && (
                  <button
                    type="button"
                    disabled={busy === m.id}
                    onClick={() => void act(m.id, () => api.post(`/api/integrations/mappings/${m.id}/verify`))}
                  >
                    Verify
                  </button>
                )}
                {m.isVerified && (
                  <button type="button" onClick={() => onReview(m.id)}>
                    Discovery
                  </button>
                )}
                {manage && (
                  <button
                    type="button"
                    disabled={busy === m.id}
                    onClick={() => {
                      if (
                        window.confirm(
                          `Remove the mapping for ${m.customerName}? Mappings that still have monitoring records must first have them retired through a discovery review.`,
                        )
                      ) {
                        void act(m.id, () => api.del(`/api/integrations/mappings/${m.id}`));
                      }
                    }}
                  >
                    Remove
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

export function PollingOverride({
  value,
  minimum,
  label,
  onSave,
}: {
  value: number | null;
  minimum: number | null;
  label: string;
  onSave: (seconds: number | null) => void;
}) {
  const [text, setText] = useState(value?.toString() ?? '');
  return (
    <span className="inline">
      <input
        aria-label={label}
        type="number"
        min={minimum ?? 60}
        className="narrow"
        placeholder="Default"
        value={text}
        onChange={(e) => setText(e.target.value)}
      />
      <button type="button" onClick={() => onSave(text ? Number(text) : null)}>
        Set
      </button>
    </span>
  );
}

function DiscoveryReview({
  mappingId,
  manage,
  onApplied,
  onClose,
}: {
  mappingId: string;
  manage: boolean;
  onApplied: () => void;
  onClose: () => void;
}) {
  const runs = useLoad(
    () => api.get<DiscoveryRun[]>(`/api/integrations/mappings/${mappingId}/discoveries`),
    [mappingId],
  );
  const [run, setRun] = useState<DiscoveryRun | null>(null);
  const [approved, setApproved] = useState<Set<string>>(new Set());
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  function show(r: DiscoveryRun) {
    setRun(r);
    setApproved(new Set(r.status === 'PendingReview' ? (r.changes ?? []).map((c) => c.id) : []));
  }

  async function open(runId: string) {
    setError(null);
    try {
      show(await api.get<DiscoveryRun>(`/api/integrations/discoveries/${runId}`));
    } catch (err) {
      setError(err);
    }
  }

  async function start() {
    setError(null);
    setBusy(true);
    try {
      show(await api.post<DiscoveryRun>(`/api/integrations/mappings/${mappingId}/discoveries`));
      runs.reload();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  async function apply() {
    if (!run) return;
    setError(null);
    setBusy(true);
    try {
      show(
        await api.post<DiscoveryRun>(`/api/integrations/discoveries/${run.id}/apply`, {
          approvedChangeIds: [...approved],
        }),
      );
      runs.reload();
      onApplied();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  const changes = run?.changes ?? [];
  const pending = run?.status === 'PendingReview';
  return (
    <section className="card">
      <div className="page-header">
        <h2>Discovery review</h2>
        <div className="page-actions">
          {manage && (
            <button type="button" className="primary" disabled={busy} onClick={() => void start()}>
              {busy ? 'Working…' : 'Run discovery'}
            </button>
          )}
          <button type="button" onClick={onClose}>
            Close
          </button>
        </div>
      </div>
      <p className="muted small">
        Discovery only proposes changes. Nothing is added, renamed or retired until approved here. Records from
        different platforms are never merged.
      </p>
      <ErrorMessage error={error ?? runs.error} />
      {runs.data && runs.data.length > 0 && (
        <ul className="small">
          {runs.data.map((r) => (
            <li key={r.id}>
              <button type="button" className="link" onClick={() => void open(r.id)}>
                {formatUtc(r.startedUtc)}
              </button>{' '}
              — {humanise(r.status)}: {r.additions} add, {r.updates} update, {r.removals} remove
            </li>
          ))}
        </ul>
      )}
      {run && (
        <>
          <p>
            <strong>{humanise(run.status)}</strong> · account <code>{run.sourceTenantId}</code> · {run.additions} add,{' '}
            {run.updates} update, {run.removals} remove
          </p>
          {run.notes && <p className="muted small">{run.notes}</p>}
          {changes.length === 0 && <p className="muted">No changes proposed.</p>}
          {changes.length > 0 && (
            <table className="table compact">
              <thead>
                <tr>
                  <th scope="col">
                    {pending && manage && (
                      <input
                        type="checkbox"
                        aria-label="Approve all"
                        checked={approved.size === changes.length}
                        onChange={(e) => setApproved(new Set(e.target.checked ? changes.map((c) => c.id) : []))}
                      />
                    )}
                  </th>
                  <th scope="col">Change</th>
                  <th scope="col">Name</th>
                  <th scope="col">Kind</th>
                  <th scope="col">Source ID</th>
                  <th scope="col">Decision</th>
                </tr>
              </thead>
              <tbody>
                {changes.map((c) => (
                  <tr key={c.id}>
                    <td>
                      {pending && manage && (
                        <input
                          type="checkbox"
                          aria-label={`Approve ${c.kind} ${c.displayName}`}
                          checked={approved.has(c.id)}
                          onChange={(e) =>
                            setApproved((s) => {
                              const next = new Set(s);
                              if (e.target.checked) next.add(c.id);
                              else next.delete(c.id);
                              return next;
                            })
                          }
                        />
                      )}
                    </td>
                    <td>{c.kind}</td>
                    <td>
                      {c.displayName}
                      {c.previousDisplayName && c.previousDisplayName !== c.displayName && (
                        <div className="muted small">was {c.previousDisplayName}</div>
                      )}
                    </td>
                    <td>{c.sourceObjectKind}</td>
                    <td>
                      <code className="small">{c.sourceObjectId}</code>
                    </td>
                    <td>{humanise(c.decision)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {pending && manage && (
            <button type="button" className="primary" disabled={busy} onClick={() => void apply()}>
              Apply {approved.size} approved change(s)
            </button>
          )}
        </>
      )}
    </section>
  );
}
