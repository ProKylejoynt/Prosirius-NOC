import { useState } from 'react';
import { Link } from 'react-router';
import { api } from '../../api/client';
import type {
  AppSettings,
  AuditEvent,
  Branding,
  IntegrationInstance,
  IntegrationType,
  Paged,
  Playlist,
  SystemStatus,
} from '../../api/types';
import { nocViews, type NocView } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import {
  ErrorMessage,
  Field,
  Loading,
  PageHeader,
  StatusBadge,
  formatBytes,
  formatUtc,
  humanise,
  useLoad,
} from '../../components/Common';
import { nocViewTitles } from '../../dashboard/layout';
import { Pager } from './HierarchyPages';

export function IntegrationsPage() {
  const { can } = useAuth();
  const types = useLoad(() => api.get<IntegrationType[]>('/api/integrations/types'), []);
  const instances = useLoad(() => api.get<IntegrationInstance[]>('/api/integrations/instances'), []);
  const [typeKey, setTypeKey] = useState('utelogy');
  const [name, setName] = useState('');
  const [error, setError] = useState<unknown>(null);

  async function create(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    try {
      await api.post('/api/integrations/instances', { typeKey, name, isEnabled: false });
      setName('');
      instances.reload();
    } catch (err) {
      setError(err);
    }
  }

  return (
    <>
      <PageHeader title="Integrations" />
      <p className="notice">
        Each connector is built only from current vendor documentation (see the evidence document per platform).
        Platforms without an implementation stay <strong>Not configured</strong> and collect no data. An implemented
        connector collects nothing until it has a stored credential, a verified customer mapping, approved discovery and
        is enabled.
      </p>
      <ErrorMessage error={error ?? types.error ?? instances.error} />
      {!types.data ? (
        <Loading />
      ) : (
        <div className="widget-grid">
          {types.data.map((t) => (
            <section key={t.key} className="card widget size-medium">
              <h2>{t.displayName}</h2>
              <p>
                <StatusBadge
                  state={
                    t.implementationStatus === 'LiveVerified'
                      ? 'Healthy'
                      : t.implementationStatus === 'NotImplemented'
                        ? 'NotConfigured'
                        : 'Warning'
                  }
                  label={humanise(t.implementationStatus)}
                />
              </p>
              <p className="muted small">
                {humanise(t.kind)} connector · evidence: <code>{t.evidenceDocument}</code> · verified actions:{' '}
                {t.verifiedActionCount} · source links: {t.supportsSourceLinks ? 'verified' : 'not verified'}
              </p>
              <details>
                <summary>Capability manifest</summary>
                <ul className="small">
                  {t.capabilities.map((c) => (
                    <li key={c.category}>
                      {humanise(c.category)}: <strong>{c.support}</strong>
                      {c.evidence && <span className="muted"> — {c.evidence}</span>}
                    </li>
                  ))}
                </ul>
              </details>
              {t.severityRules && t.severityRules.length > 0 && (
                <details>
                  <summary>Severity mapping</summary>
                  <ul className="small">
                    {t.severityRules.map((r) => (
                      <li key={r.sourceSeverity}>
                        {r.sourceSeverity} → <strong>{r.severity}</strong> <span className="muted">({r.evidence})</span>
                      </li>
                    ))}
                  </ul>
                </details>
              )}
              {t.actions && t.actions.length > 0 && (
                <p className="muted small">
                  Remote actions: {t.actions.map((a) => a.displayName).join(', ')} (requires RemoteActionsExecute)
                </p>
              )}
            </section>
          ))}
        </div>
      )}
      <PageHeader title="Connector instances" />
      {can('IntegrationsManage') ? (
        <form className="card form" onSubmit={create}>
          <label className="field">
            <span>Connector type *</span>
            <select value={typeKey} onChange={(e) => setTypeKey(e.target.value)}>
              {types.data?.map((t) => (
                <option key={t.key} value={t.key}>
                  {t.displayName}
                </option>
              ))}
            </select>
          </label>
          <Field label="Instance name" name="name" value={name} onChange={setName} required maxLength={200} />
          <button className="primary" type="submit">
            Add instance (disabled)
          </button>
        </form>
      ) : (
        <p className="muted">
          Managing connector instances requires the IntegrationsManage permission, which no role has by default.
        </p>
      )}
      {instances.data && instances.data.length === 0 && <p className="muted">No connector instances configured.</p>}
      {instances.data && instances.data.length > 0 && (
        <table className="table">
          <thead>
            <tr>
              <th scope="col">Instance</th>
              <th scope="col">Type</th>
              <th scope="col">Health</th>
              <th scope="col">Polling</th>
            </tr>
          </thead>
          <tbody>
            {instances.data.map((i) => (
              <tr key={i.id}>
                <td>
                  <Link to={`/admin/integrations/${i.id}`}>{i.name}</Link>
                  {!i.isEnabled && <div className="muted small">Disabled</div>}
                </td>
                <td>{i.typeKey}</td>
                <td>
                  <StatusBadge
                    state={i.healthState}
                    label={i.healthState === 'NotConfigured' ? 'Not configured' : undefined}
                  />
                  <div className="muted small">{i.statusMessage}</div>
                </td>
                <td>
                  {i.pollingIntervalSeconds ? `${i.pollingIntervalSeconds}s` : 'Default'}
                  <div className="muted small">Last success {formatUtc(i.lastSuccessUtc)}</div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}

export function SettingsPage() {
  const { can, reloadBranding } = useAuth();
  const branding = useLoad(() => api.get<Branding>('/api/branding'), []);
  const settings = useLoad(() => api.get<AppSettings>('/api/settings'), []);
  const playlist = useLoad(() => api.get<Playlist>('/api/dashboard/playlist'), []);
  // Unsaved edits are held as drafts; until the user edits, the loaded values are shown.
  const [bDraft, setB] = useState<Branding | null>(null);
  const [pollingDraft, setPolling] = useState<string | null>(null);
  const [pDraft, setP] = useState<Playlist | null>(null);
  const b = bDraft ?? branding.data;
  const polling = pollingDraft ?? (settings.data ? String(settings.data.defaultPollingIntervalSeconds) : '');
  const p = pDraft ?? playlist.data;
  const [error, setError] = useState<unknown>(null);
  const [message, setMessage] = useState<string | null>(null);

  if (!can('SettingsManage')) return <ErrorMessage error={settings.error} />;

  async function save(action: () => Promise<unknown>, done: string) {
    setError(null);
    setMessage(null);
    try {
      await action();
      setMessage(done);
    } catch (e) {
      setError(e);
    }
  }

  return (
    <>
      <PageHeader title="Settings" />
      <ErrorMessage error={error} />
      {message && <p role="status">{message}</p>}
      {b && (
        <form
          className="card form"
          onSubmit={(e) => {
            e.preventDefault();
            void save(async () => {
              await api.put('/api/branding', b);
              await reloadBranding();
            }, 'Branding saved.');
          }}
        >
          <h2>Branding</h2>
          <Field
            label="Product name"
            name="productName"
            value={b.productName}
            onChange={(v) => setB({ ...b, productName: v })}
            required
            maxLength={60}
          />
          <Field
            label="Organisation"
            name="organisationName"
            value={b.organisationName}
            onChange={(v) => setB({ ...b, organisationName: v })}
            required
            maxLength={100}
          />
          <Field
            label="Primary colour (#RRGGBB)"
            name="primaryColour"
            value={b.primaryColour}
            onChange={(v) => setB({ ...b, primaryColour: v })}
            required
            maxLength={7}
          />
          <Field
            label="Accent colour (#RRGGBB)"
            name="accentColour"
            value={b.accentColour}
            onChange={(v) => setB({ ...b, accentColour: v })}
            required
            maxLength={7}
          />
          <button className="primary" type="submit">
            Save branding
          </button>
        </form>
      )}
      <form
        className="card form"
        onSubmit={(e) => {
          e.preventDefault();
          void save(
            () =>
              api.put('/api/settings', {
                defaultPollingIntervalSeconds: Number(polling),
                minimumPollingIntervalSeconds: 0,
                maximumPollingIntervalSeconds: 0,
              }),
            'Polling default saved.',
          );
        }}
      >
        <h2>Monitoring defaults</h2>
        <Field
          label="Default polling interval (seconds)"
          name="polling"
          type="number"
          value={polling}
          onChange={setPolling}
          required
        />
        <p className="muted small">
          Default 300 seconds (five minutes). Platform, customer and device overrides are bounded by each connector's
          documented API limits.
        </p>
        <button className="primary" type="submit">
          Save default
        </button>
      </form>
      {p && (
        <form
          className="card form"
          onSubmit={(e) => {
            e.preventDefault();
            void save(() => api.put('/api/dashboard/playlist', p), 'Large-screen playlist saved.');
          }}
        >
          <h2>Large-screen rotation</h2>
          <Field
            label="Playlist name"
            name="playlistName"
            value={p.name}
            onChange={(v) => setP({ ...p, name: v })}
            required
            maxLength={100}
          />
          <Field
            label="Interval (seconds, 10–3600)"
            name="intervalSeconds"
            type="number"
            value={String(p.intervalSeconds)}
            onChange={(v) => setP({ ...p, intervalSeconds: Number(v) })}
            required
          />
          <fieldset>
            <legend>Views</legend>
            {nocViews.map((v: NocView) => (
              <label key={v} className="check">
                <input
                  type="checkbox"
                  checked={p.views.includes(v)}
                  onChange={() =>
                    setP({ ...p, views: p.views.includes(v) ? p.views.filter((x) => x !== v) : [...p.views, v] })
                  }
                />{' '}
                {nocViewTitles[v]}
              </label>
            ))}
          </fieldset>
          <button className="primary" type="submit">
            Save playlist
          </button>
        </form>
      )}
    </>
  );
}

export function AuditPage() {
  const [category, setCategory] = useState('');
  const [page, setPage] = useState(1);
  const events = useLoad(
    () => api.get<Paged<AuditEvent>>(`/api/audit?page=${page}&pageSize=50&category=${encodeURIComponent(category)}`),
    [page, category],
  );
  const categories = [
    '',
    'authentication',
    'authorization',
    'hierarchy',
    'access',
    'integration',
    'secrets',
    'settings',
    'dashboard',
    'error',
    'system',
  ];
  return (
    <>
      <PageHeader title="Audit log">
        <label>
          Category{' '}
          <select
            value={category}
            onChange={(e) => {
              setPage(1);
              setCategory(e.target.value);
            }}
          >
            {categories.map((c) => (
              <option key={c} value={c}>
                {c || 'All'}
              </option>
            ))}
          </select>
        </label>
      </PageHeader>
      <ErrorMessage error={events.error} />
      {!events.data ? (
        <Loading />
      ) : (
        <>
          <table className="table compact">
            <thead>
              <tr>
                <th scope="col">Time</th>
                <th scope="col">Actor</th>
                <th scope="col">Action</th>
                <th scope="col">Outcome</th>
                <th scope="col">Target</th>
                <th scope="col">Details</th>
              </tr>
            </thead>
            <tbody>
              {events.data.items.map((e) => (
                <tr key={e.id}>
                  <td>{formatUtc(e.timestampUtc)}</td>
                  <td>{e.actor}</td>
                  <td>
                    {e.category} / {e.action}
                  </td>
                  <td>
                    <StatusBadge state={e.outcome} />
                  </td>
                  <td className="small">{[e.targetType, e.targetId].filter(Boolean).join(' ')}</td>
                  <td className="small details-cell">{e.details}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <Pager
            page={events.data.page}
            pageSize={events.data.pageSize}
            total={events.data.totalCount}
            onPage={setPage}
          />
        </>
      )}
    </>
  );
}

export function SystemStatusPage() {
  const status = useLoad(() => api.get<SystemStatus>('/api/system/status'), []);
  if (status.error) return <ErrorMessage error={status.error} />;
  if (!status.data) return <Loading />;
  const s = status.data;
  return (
    <>
      <PageHeader title="System health">
        <button onClick={status.reload}>Refresh</button>
      </PageHeader>
      {s.recoveredFromUncleanStop && (
        <p className="error" role="alert">
          The service recovered from an unclean stop. See the audit log (system) for details.
        </p>
      )}
      <dl className="card details">
        <dt>Version</dt>
        <dd>{s.version}</dd>
        <dt>Environment</dt>
        <dd>{s.environment}</dd>
        <dt>Sign-in mode</dt>
        <dd>{humanise(s.authenticationMode)}</dd>
        <dt>Database</dt>
        <dd>
          {s.databaseProvider} <StatusBadge state={s.databaseReachable ? 'Healthy' : 'Disconnected'} />
        </dd>
        <dt>Uptime</dt>
        <dd>
          {Math.round(s.uptimeSeconds / 60)} min (since {formatUtc(s.startedUtc)})
        </dd>
        <dt>Process memory</dt>
        <dd>
          {formatBytes(s.workingSetBytes)} working set · {formatBytes(s.managedHeapBytes)} managed heap
        </dd>
        <dt>CPU time</dt>
        <dd>
          {s.processorTimeSeconds.toFixed(1)} s across {s.processorCount} logical processors
        </dd>
        <dt>Data disk free</dt>
        <dd>{formatBytes(s.dataDiskFreeBytes)}</dd>
        <dt>Scheduler</dt>
        <dd>
          <StatusBadge state={s.schedulerHealthy ? 'Healthy' : 'Warning'} /> last tick{' '}
          {formatUtc(s.schedulerLastTickUtc)} · {s.runningPolls?.length ?? 0} poll(s) running
        </dd>
        <dt>Last backup</dt>
        <dd>
          <StatusBadge state="NotConfigured" label={s.backupStatus} />
        </dd>
        <dt>Restore test</dt>
        <dd>
          <StatusBadge state="NotConfigured" label={s.restoreTestStatus} />
        </dd>
      </dl>
      <h2>Connector polling (since last restart)</h2>
      {!s.connectors || s.connectors.length === 0 ? (
        <p className="muted">No connector has polled since the service started.</p>
      ) : (
        <table className="table compact">
          <thead>
            <tr>
              <th scope="col">Instance</th>
              <th scope="col">Last run</th>
              <th scope="col">Duration</th>
              <th scope="col">Observed / updated</th>
              <th scope="col">Alarms opened / cleared</th>
              <th scope="col">Runs (failed)</th>
            </tr>
          </thead>
          <tbody>
            {s.connectors.map((c) => (
              <tr key={c.instanceId}>
                <td>
                  <Link to={`/admin/integrations/${c.instanceId}`}>{c.instanceId.slice(0, 8)}</Link>
                </td>
                <td>
                  <StatusBadge state={c.lastSucceeded ? 'Success' : 'Failure'} /> {formatUtc(c.lastRunUtc)}
                  {c.lastError && <div className="muted small">{c.lastError}</div>}
                </td>
                <td>{(c.lastDurationMs / 1000).toFixed(1)} s</td>
                <td>
                  {c.observed} / {c.updated}
                  {c.pendingDiscovery > 0 && (
                    <div className="muted small">{c.pendingDiscovery} awaiting discovery review</div>
                  )}
                </td>
                <td>
                  {c.alarmsOpened} / {c.alarmsCleared}
                </td>
                <td>
                  {c.totalRuns} ({c.failedRuns})
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}
