import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { api } from '../../api/client';
import type {
  Alarm,
  Customer,
  MonitoringRecord,
  MonitoringRecordDetail,
  Paged,
  SourceActionResult,
  SourceAlarmHistory,
} from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { ErrorMessage, Loading, PageHeader, StatusBadge, formatUtc, humanise, useLoad } from '../../components/Common';
import { PollingOverride } from '../admin/IntegrationDetailPage';

/** Builds a query string, leaving out empty values so the server sees "not specified". */
function queryString(values: Record<string, string | number | boolean>): string {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(values)) {
    if (value !== '') params.set(key, String(value));
  }
  return params.toString();
}

function CustomerFilter({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  const customers = useLoad(() => api.get<Paged<Customer>>('/api/customers?pageSize=200'), []);
  return (
    <label className="field inline">
      <span>Customer</span>
      <select value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">All my customers</option>
        {customers.data?.items.map((c) => (
          <option key={c.id} value={c.id}>
            {c.name}
          </option>
        ))}
      </select>
    </label>
  );
}

/** Freshness cue: a record is current only while its instance is connected and its last sync is within the stale threshold. */
function Freshness({ isCurrent, lastSync }: { isCurrent: boolean; lastSync: string | null }) {
  return (
    <span className="small">
      {isCurrent ? 'Synced' : <strong>Stale</strong>} {formatUtc(lastSync)}
    </span>
  );
}

function Pager({
  page,
  total,
  pageSize,
  onPage,
}: {
  page: number;
  total: number;
  pageSize: number;
  onPage: (p: number) => void;
}) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  return (
    <div className="inline">
      <button type="button" disabled={page <= 1} onClick={() => onPage(page - 1)}>
        Previous
      </button>
      <span className="muted small">
        Page {page} of {pages} · {total} total
      </span>
      <button type="button" disabled={page >= pages} onClick={() => onPage(page + 1)}>
        Next
      </button>
    </div>
  );
}

export function MonitoringRecordsPage() {
  const [customerId, setCustomerId] = useState('');
  const [search, setSearch] = useState('');
  const [query, setQuery] = useState('');
  const [page, setPage] = useState(1);
  const records = useLoad(
    () =>
      api.get<Paged<MonitoringRecord>>(
        `/api/monitoring/records?${queryString({ page, pageSize: 50, customerId, search: query })}`,
      ),
    [page, customerId, query],
  );

  return (
    <>
      <PageHeader title="Monitored devices" />
      <p className="muted">
        Records reported by connected monitoring platforms, shown exactly as each platform reports them. Records from
        different platforms are kept separate and never merged.
      </p>
      <form
        className="inline"
        role="search"
        onSubmit={(e) => {
          e.preventDefault();
          setPage(1);
          setQuery(search);
        }}
      >
        <CustomerFilter
          value={customerId}
          onChange={(v) => {
            setPage(1);
            setCustomerId(v);
          }}
        />
        <label className="sr-only" htmlFor="record-search">
          Search devices
        </label>
        <input
          id="record-search"
          value={search}
          maxLength={100}
          placeholder="Name or source ID"
          onChange={(e) => setSearch(e.target.value)}
        />
        <button type="submit">Search</button>
      </form>
      <ErrorMessage error={records.error} />
      {!records.data ? (
        <Loading />
      ) : records.data.items.length === 0 ? (
        <p className="muted">
          No monitoring records. A platform must be connected, mapped and its discovery approved first.
        </p>
      ) : (
        <>
          <table className="table">
            <thead>
              <tr>
                <th scope="col">Device</th>
                <th scope="col">Customer</th>
                <th scope="col">Platform</th>
                <th scope="col">Status</th>
                <th scope="col">Active alarms</th>
                <th scope="col">Last sync</th>
              </tr>
            </thead>
            <tbody>
              {records.data.items.map((r) => (
                <tr key={r.id}>
                  <td>
                    <Link to={`/monitoring/records/${r.id}`}>{r.displayName}</Link>
                    <div className="muted small">{r.sourceObjectKind}</div>
                  </td>
                  <td>{r.customerName}</td>
                  <td>
                    {r.platformDisplayName}
                    <div className="muted small">{r.integrationInstanceName}</div>
                  </td>
                  <td>
                    <StatusBadge state={r.effectiveState} />
                    {r.stateReason && <div className="muted small">{r.stateReason}</div>}
                  </td>
                  <td>{r.activeAlarms}</td>
                  <td>
                    <Freshness isCurrent={r.isCurrent} lastSync={r.lastSuccessfulSyncUtc} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <Pager page={page} total={records.data.totalCount} pageSize={records.data.pageSize} onPage={setPage} />
        </>
      )}
    </>
  );
}

export function MonitoringRecordPage() {
  const { id = '' } = useParams();
  const { can } = useAuth();
  const detail = useLoad(() => api.get<MonitoringRecordDetail>(`/api/monitoring/records/${id}`), [id]);
  const [history, setHistory] = useState<SourceAlarmHistory | null>(null);
  const [days, setDays] = useState('7');
  const [error, setError] = useState<unknown>(null);

  async function loadHistory() {
    setError(null);
    try {
      const to = new Date();
      const from = new Date(to.getTime() - Number(days) * 86_400_000);
      setHistory(
        await api.get<SourceAlarmHistory>(
          `/api/monitoring/records/${id}/source-alarm-history?fromUtc=${from.toISOString()}&toUtc=${to.toISOString()}`,
        ),
      );
    } catch (err) {
      setError(err);
    }
  }

  async function setPolling(seconds: number | null) {
    setError(null);
    try {
      await api.put(`/api/monitoring/records/${id}/polling`, { pollingIntervalSeconds: seconds });
      detail.reload();
    } catch (err) {
      setError(err);
    }
  }

  if (detail.error) return <ErrorMessage error={detail.error} />;
  if (!detail.data) return <Loading />;
  const { record, alarms, fallbackHistory, sourceAlarmHistoryAvailable } = detail.data;
  return (
    <>
      <PageHeader title={record.displayName}>
        <Link to="/monitoring">All devices</Link>
      </PageHeader>
      <section className="card">
        <p>
          <StatusBadge state={record.effectiveState} />{' '}
          <Freshness isCurrent={record.isCurrent} lastSync={record.lastSuccessfulSyncUtc} />
        </p>
        {record.stateReason && <p>{record.stateReason}</p>}
        {record.sourceStateText && <p className="muted small">Source: {record.sourceStateText}</p>}
        <dl className="details">
          <dt>Customer</dt>
          <dd>{record.customerName}</dd>
          <dt>Platform</dt>
          <dd>
            {record.platformDisplayName} ({record.integrationInstanceName})
          </dd>
          <dt>Source account</dt>
          <dd>
            <code>{record.sourceTenantId}</code>
          </dd>
          <dt>Source ID</dt>
          <dd>
            <code>{record.sourceObjectId}</code> ({record.sourceObjectKind})
          </dd>
          <dt>Source link</dt>
          <dd>
            {record.sourceLink ? (
              <a href={record.sourceLink}>Open in platform</a>
            ) : (
              'Not available (no documented link format)'
            )}
          </dd>
          <dt>Polling override</dt>
          <dd>
            {can('IntegrationsManage') ? (
              <PollingOverride
                value={record.pollingIntervalSeconds}
                minimum={null}
                label="Device polling override"
                onSave={(s) => void setPolling(s)}
              />
            ) : record.pollingIntervalSeconds ? (
              `${record.pollingIntervalSeconds}s`
            ) : (
              'Default'
            )}
          </dd>
          {Object.entries(record.attributes).map(([k, v]) => (
            <div key={k}>
              <dt>{k}</dt>
              <dd>{v}</dd>
            </div>
          ))}
        </dl>
      </section>
      <ErrorMessage error={error} />
      <h2>Alarms</h2>
      <AlarmTable alarms={alarms} onChanged={detail.reload} showRecord={false} />
      <h2>Status history (recorded here)</h2>
      <p className="muted small">State changes observed by this application, kept for 90 days.</p>
      {fallbackHistory.length === 0 ? (
        <p className="muted">No state changes recorded.</p>
      ) : (
        <table className="table compact">
          <thead>
            <tr>
              <th scope="col">When</th>
              <th scope="col">From</th>
              <th scope="col">To</th>
              <th scope="col">Source text</th>
            </tr>
          </thead>
          <tbody>
            {fallbackHistory.map((h) => (
              <tr key={h.changedUtc + h.toState}>
                <td>{formatUtc(h.changedUtc)}</td>
                <td>{humanise(h.fromState)}</td>
                <td>{humanise(h.toState)}</td>
                <td className="small">{h.sourceStateText}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <h2>Alarm history from the platform</h2>
      {sourceAlarmHistoryAvailable ? (
        <>
          <div className="inline">
            <label>
              Last{' '}
              <select value={days} onChange={(e) => setDays(e.target.value)}>
                <option value="1">1 day</option>
                <option value="7">7 days</option>
                <option value="31">31 days</option>
              </select>
            </label>
            <button type="button" onClick={() => void loadHistory()}>
              Read from platform
            </button>
          </div>
          {history && (
            <>
              {history.message && <p className="muted small">{history.message}</p>}
              {history.items.length === 0 ? (
                <p className="muted">The platform reported no alarms in this period.</p>
              ) : (
                <table className="table compact">
                  <thead>
                    <tr>
                      <th scope="col">Raised</th>
                      <th scope="col">Cleared</th>
                      <th scope="col">Severity</th>
                      <th scope="col">Summary</th>
                    </tr>
                  </thead>
                  <tbody>
                    {history.items.map((h) => (
                      <tr key={h.sourceAlarmId}>
                        <td>{formatUtc(h.raisedUtc)}</td>
                        <td>{h.isActive ? 'Active' : formatUtc(h.clearedUtc)}</td>
                        <td>
                          {h.severity ? <StatusBadge state={h.severity} /> : 'Unmapped'}{' '}
                          <span className="muted small">({h.sourceSeverity})</span>
                        </td>
                        <td>{h.summary}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </>
          )}
        </>
      ) : (
        <p className="muted">This platform does not provide alarm history.</p>
      )}
    </>
  );
}

export function AlarmsPage() {
  const [customerId, setCustomerId] = useState('');
  const [activeOnly, setActiveOnly] = useState(true);
  const [page, setPage] = useState(1);
  const alarms = useLoad(
    () =>
      api.get<Paged<Alarm>>(`/api/monitoring/alarms?${queryString({ page, pageSize: 50, customerId, activeOnly })}`),
    [page, customerId, activeOnly],
  );
  return (
    <>
      <PageHeader title="Alarms" />
      <div className="inline">
        <CustomerFilter
          value={customerId}
          onChange={(v) => {
            setPage(1);
            setCustomerId(v);
          }}
        />
        <label className="checkbox">
          <input
            type="checkbox"
            checked={activeOnly}
            onChange={(e) => {
              setPage(1);
              setActiveOnly(e.target.checked);
            }}
          />{' '}
          Active only
        </label>
      </div>
      <ErrorMessage error={alarms.error} />
      {!alarms.data ? (
        <Loading />
      ) : (
        <>
          <AlarmTable alarms={alarms.data.items} onChanged={alarms.reload} showRecord />
          <Pager page={page} total={alarms.data.totalCount} pageSize={alarms.data.pageSize} onPage={setPage} />
        </>
      )}
    </>
  );
}

function AlarmTable({
  alarms,
  onChanged,
  showRecord,
}: {
  alarms: Alarm[];
  onChanged: () => void;
  showRecord: boolean;
}) {
  const [error, setError] = useState<unknown>(null);
  const [result, setResult] = useState<SourceActionResult | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  async function acknowledge(a: Alarm) {
    if (
      !window.confirm(
        `Acknowledge "${a.summary}" in ${a.platformDisplayName}? This changes the alert at the source platform and is recorded in the audit log.`,
      )
    ) {
      return;
    }

    setError(null);
    setResult(null);
    setBusy(a.id);
    try {
      setResult(await api.post<SourceActionResult>(`/api/monitoring/alarms/${a.id}/acknowledge`));
      onChanged();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(null);
    }
  }

  if (alarms.length === 0) return <p className="muted">No alarms.</p>;
  return (
    <>
      <ErrorMessage error={error} />
      {result && (
        <p role="status">
          <StatusBadge
            state={result.succeeded ? 'Success' : 'Failure'}
            label={result.succeeded ? 'Acknowledged' : 'Not acknowledged'}
          />{' '}
          {result.summary}
        </p>
      )}
      <table className="table">
        <thead>
          <tr>
            <th scope="col">Severity</th>
            <th scope="col">Summary</th>
            {showRecord && <th scope="col">Device</th>}
            <th scope="col">Raised</th>
            <th scope="col">State</th>
            <th scope="col">Actions</th>
          </tr>
        </thead>
        <tbody>
          {alarms.map((a) => (
            <tr key={a.id}>
              <td>
                <StatusBadge state={a.severity} />
                <div className="muted small" title={a.severityMappingEvidence}>
                  {a.platformDisplayName}: {a.sourceSeverity}
                </div>
              </td>
              <td>
                {a.summary}
                {!a.isCurrent && (
                  <div className="small">
                    <strong>Stale</strong> — platform not currently reachable
                  </div>
                )}
              </td>
              {showRecord && (
                <td>
                  <Link to={`/monitoring/records/${a.monitoringRecordId}`}>{a.recordName}</Link>
                  <div className="muted small">{a.customerName}</div>
                </td>
              )}
              <td>{formatUtc(a.raisedUtc)}</td>
              <td>
                {humanise(a.state)}
                {a.clearedUtc && (
                  <div className="muted small">
                    Cleared {formatUtc(a.clearedUtc)}
                    {a.clearedReason ? ` — ${a.clearedReason}` : ''}
                  </div>
                )}
                {a.acknowledgedAtSource && (
                  <div className="muted small">
                    Acknowledged at source{a.acknowledgedBy ? ` by ${a.acknowledgedBy}` : ''}
                  </div>
                )}
              </td>
              <td>
                {a.canAcknowledge && (
                  <button type="button" disabled={busy === a.id} onClick={() => void acknowledge(a)}>
                    {busy === a.id ? 'Acknowledging…' : 'Acknowledge'}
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
