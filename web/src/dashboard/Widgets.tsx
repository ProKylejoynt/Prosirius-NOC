import { useState } from 'react';
import { Link } from 'react-router';
import { api } from '../api/client';
import type { DashboardSummary, SearchHit, WidgetKind } from '../api/types';
import { ErrorMessage, StatusBadge, UnavailableNotice, formatUtc } from '../components/Common';

function Metric({ label, value }: { label: string; value: number }) {
  return (
    <div className="metric">
      <span className="metric-value">{value.toLocaleString('en-ZA')}</span>
      <span className="metric-label">{label}</span>
    </div>
  );
}

/** Shown above the dashboard while any enabled monitoring platform cannot be reached, so stale data is never mistaken for current. */
export function DisconnectedBanner({ summary }: { summary: DashboardSummary }) {
  const down = summary.platforms.filter((p) => p.health === 'Disconnected');
  if (down.length === 0) return null;
  return (
    <div className="error" role="alert">
      <strong>Monitoring platform disconnected:</strong> {down.map((p) => p.displayName).join(', ')}. Its devices show
      Unknown and are excluded from status totals until the next successful poll. {down[0]!.message}
    </div>
  );
}

export function HierarchyTotalsWidget({ summary }: { summary: DashboardSummary }) {
  const t = summary.totals;
  return (
    <div className="metrics">
      <Metric label="Customers" value={t.customers} />
      <Metric label="Sites" value={t.sites} />
      <Metric label="Rooms" value={t.rooms} />
      <Metric label="Device records" value={t.devices} />
    </div>
  );
}

export function DeviceStatusWidget({ summary }: { summary: DashboardSummary }) {
  const s = summary.deviceStatus;
  if (s.availability.state !== 'Available' || s.online === null) {
    return <UnavailableNotice availability={s.availability} />;
  }
  return (
    <>
      <div className="metrics">
        <Metric label="Online" value={s.online} />
        {s.critical !== undefined && s.critical !== null && <Metric label="Critical" value={s.critical} />}
        <Metric label="Offline" value={s.offline ?? 0} />
        <Metric label="Warning" value={s.warning ?? 0} />
        <Metric label="Unknown / stale" value={s.unknown ?? 0} />
      </div>
      <p className="muted">
        {s.monitoringRecords.toLocaleString('en-ZA')} monitored records. Oldest current sync:{' '}
        {formatUtc(s.oldestCurrentSyncUtc)}. Stale records count as unknown. Status comes only from connected platforms;
        Utelogy status is derived from its active alerts (it reports no online/offline state).{' '}
        <Link to="/monitoring">View devices</Link>
      </p>
    </>
  );
}

export function CriticalAlarmsWidget({ summary }: { summary: DashboardSummary }) {
  const a = summary.alarms;
  if (a.availability.state !== 'Available' || a.critical === null) {
    return <UnavailableNotice availability={a.availability} />;
  }
  return (
    <div className="metrics">
      <Metric label="Critical" value={a.critical} />
      <Metric label="Warning" value={a.warning ?? 0} />
      <Metric label="Information" value={a.information ?? 0} />
      <p className="muted small">
        <Link to="/alarms">View alarms</Link>
      </p>
    </div>
  );
}

export function PlatformConnectivityWidget({ summary }: { summary: DashboardSummary }) {
  return (
    <table className="table compact">
      <caption className="sr-only">Monitoring platform connectivity</caption>
      <thead>
        <tr>
          <th scope="col">Platform</th>
          <th scope="col">Status</th>
          <th scope="col">Instances</th>
          <th scope="col">Last success</th>
        </tr>
      </thead>
      <tbody>
        {summary.platforms.map((p) => (
          <tr key={p.typeKey}>
            <td>{p.displayName}</td>
            <td>
              <StatusBadge state={p.health} label={p.health === 'NotConfigured' ? 'Not configured' : undefined} />
              <div className="muted small">{p.message}</div>
            </td>
            <td>{p.instances}</td>
            <td>{formatUtc(p.lastSuccessUtc)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

export function SearchWidget() {
  const [query, setQuery] = useState('');
  const [hits, setHits] = useState<SearchHit[] | null>(null);
  const [error, setError] = useState<unknown>(null);

  async function search(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    try {
      setHits(await api.get<SearchHit[]>(`/api/search?q=${encodeURIComponent(query)}`));
    } catch (err) {
      setError(err);
    }
  }

  return (
    <form onSubmit={search} role="search">
      <div className="inline">
        <label className="sr-only" htmlFor="dashboard-search">
          Search customers and sites
        </label>
        <input
          id="dashboard-search"
          value={query}
          minLength={2}
          maxLength={100}
          placeholder="Customer, code or site (2+ characters)"
          onChange={(e) => setQuery(e.target.value)}
        />
        <button type="submit">Search</button>
      </div>
      <ErrorMessage error={error} />
      {hits && hits.length === 0 && <p className="muted">No matching customers or sites in your scope.</p>}
      {hits && hits.length > 0 && (
        <ul className="hits">
          {hits.map((h) => (
            <li key={`${h.kind}-${h.id}`}>
              <Link to={h.kind === 'customer' ? `/admin/customers/${h.id}` : `/admin/sites/${h.id}`}>{h.name}</Link>{' '}
              <span className="muted">
                {h.kind === 'customer' ? 'Customer' : 'Site'}
                {h.detail ? ` · ${h.detail}` : ''}
              </span>
            </li>
          ))}
        </ul>
      )}
    </form>
  );
}

export function renderWidget(kind: WidgetKind, summary: DashboardSummary) {
  switch (kind) {
    case 'HierarchyTotals':
      return <HierarchyTotalsWidget summary={summary} />;
    case 'DeviceStatusCounts':
      return <DeviceStatusWidget summary={summary} />;
    case 'CriticalAlarms':
      return <CriticalAlarmsWidget summary={summary} />;
    case 'PlatformConnectivity':
      return <PlatformConnectivityWidget summary={summary} />;
    case 'CustomerAvailability':
      return <UnavailableNotice availability={summary.customerAvailability} />;
    case 'OpenTicketReferences':
      return <UnavailableNotice availability={summary.openTicketReferences} />;
    case 'AssignedIncidents':
      return <UnavailableNotice availability={summary.assignedIncidents} />;
    case 'RecentEvents':
      return <UnavailableNotice availability={summary.recentEvents} />;
    case 'CustomerSiteSearch':
      return <SearchWidget />;
  }
}
