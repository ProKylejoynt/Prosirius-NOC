import { useEffect, useState } from 'react';
import { Link } from 'react-router';
import { api } from '../api/client';
import type { DashboardSummary, NocView, Playlist } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { ErrorMessage, UnavailableNotice, formatUtc, useLoad } from '../components/Common';
import { nextViewIndex, nocViewTitles } from './layout';
import {
  CriticalAlarmsWidget,
  DisconnectedBanner,
  DeviceStatusWidget,
  HierarchyTotalsWidget,
  PlatformConnectivityWidget,
} from './Widgets';

const REFRESH_MS = 60_000;

function NocViewContent({ view, summary }: { view: NocView; summary: DashboardSummary }) {
  switch (view) {
    case 'Overall':
      return (
        <div className="noc-grid">
          <section className="noc-panel">
            <h2>Device status</h2>
            <DeviceStatusWidget summary={summary} />
          </section>
          <section className="noc-panel">
            <h2>Critical alarms</h2>
            <CriticalAlarmsWidget summary={summary} />
          </section>
          <section className="noc-panel">
            <h2>Estate</h2>
            <HierarchyTotalsWidget summary={summary} />
          </section>
        </div>
      );
    case 'CustomerMonitoring':
      return (
        <section className="noc-panel">
          <h2>Customer availability</h2>
          <UnavailableNotice availability={summary.customerAvailability} />
        </section>
      );
    case 'CriticalAlarms':
      return (
        <section className="noc-panel">
          <h2>Critical alarms</h2>
          <CriticalAlarmsWidget summary={summary} />
        </section>
      );
    case 'ActiveIncidents':
      return (
        <section className="noc-panel">
          <h2>Active ticket references</h2>
          <UnavailableNotice availability={summary.openTicketReferences} />
        </section>
      );
    case 'PlatformConnectivity':
      return (
        <section className="noc-panel">
          <h2>Platform connectivity</h2>
          <PlatformConnectivityWidget summary={summary} />
        </section>
      );
  }
}

/** Dedicated dark large-screen view with playlist rotation. */
export function NocPage() {
  const { branding } = useAuth();
  const summary = useLoad(() => api.get<DashboardSummary>('/api/dashboard/summary'), []);
  const playlist = useLoad(() => api.get<Playlist>('/api/dashboard/playlist'), []);
  const [index, setIndex] = useState(0);
  const [paused, setPaused] = useState(false);

  const views = playlist.data?.views ?? [];
  const interval = (playlist.data?.intervalSeconds ?? 30) * 1000;

  useEffect(() => {
    if (paused || views.length <= 1) return;
    const handle = window.setInterval(() => setIndex((i) => nextViewIndex(i, views.length)), interval);
    return () => window.clearInterval(handle);
  }, [paused, views.length, interval]);

  const { reload } = summary;
  useEffect(() => {
    const handle = window.setInterval(reload, REFRESH_MS);
    return () => window.clearInterval(handle);
  }, [reload]);

  const view = views[index % Math.max(views.length, 1)];

  return (
    <div className="theme-noc noc-screen">
      <header className="noc-header">
        <strong>{branding.productName}</strong>
        <span aria-live="polite">{view ? nocViewTitles[view] : 'No views configured'}</span>
        <span className="noc-controls">
          <span className="small">
            {views.length > 0 ? `${(index % views.length) + 1}/${views.length}` : ''} · every {interval / 1000}s ·
            updated {formatUtc(summary.data?.generatedUtc ?? null)}
          </span>
          <button onClick={() => setPaused((p) => !p)}>{paused ? 'Resume rotation' : 'Pause rotation'}</button>
          <button onClick={() => setIndex((i) => nextViewIndex(i, views.length))}>Next view</button>
          <Link to="/">Exit NOC view</Link>
        </span>
      </header>
      <main className="noc-body">
        <ErrorMessage error={summary.error ?? playlist.error} />
        {summary.data && <DisconnectedBanner summary={summary.data} />}
        {summary.data && view && <NocViewContent view={view} summary={summary.data} />}
      </main>
    </div>
  );
}
