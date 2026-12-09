import { useEffect, useState } from 'react';
import { api } from '../api/client';
import type { DashboardSummary, Layout, WidgetPlacement, WidgetSize } from '../api/types';
import { ErrorMessage, Loading, PageHeader, formatUtc, useLoad } from '../components/Common';
import { completeLayout, moveWidget, resizeWidget, toggleWidget, widgetTitles } from './layout';
import { DisconnectedBanner, renderWidget } from './Widgets';

const REFRESH_MS = 60_000;

export function DashboardPage() {
  const summary = useLoad(() => api.get<DashboardSummary>('/api/dashboard/summary'), []);
  const layout = useLoad(() => api.get<Layout>('/api/dashboard/layouts/Standard'), []);
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState<WidgetPlacement[]>([]);
  const [saveError, setSaveError] = useState<unknown>(null);
  const [saved, setSaved] = useState<Layout | null>(null);

  const { reload } = summary;
  useEffect(() => {
    const handle = window.setInterval(reload, REFRESH_MS);
    return () => window.clearInterval(handle);
  }, [reload]);

  const current = saved ?? layout.data;
  if (summary.error || layout.error) return <ErrorMessage error={summary.error ?? layout.error} />;
  if (!summary.data || !current) return <Loading />;

  function startEditing() {
    setDraft(completeLayout(current!.widgets));
    setEditing(true);
  }

  async function save() {
    setSaveError(null);
    try {
      setSaved(await api.put<Layout>('/api/dashboard/layouts/Standard', { widgets: draft }));
      setEditing(false);
    } catch (e) {
      setSaveError(e);
    }
  }

  async function reset() {
    setSaveError(null);
    try {
      setSaved(await api.del<Layout>('/api/dashboard/layouts/Standard'));
      setEditing(false);
    } catch (e) {
      setSaveError(e);
    }
  }

  const widgets = editing ? draft : current.widgets;

  return (
    <>
      <PageHeader title="Dashboard">
        <span className="muted small">Updated {formatUtc(summary.data.generatedUtc)}</span>
        {!editing && <button onClick={startEditing}>Customise layout</button>}
        {editing && (
          <>
            <button className="primary" onClick={save}>
              Save layout
            </button>
            <button onClick={() => setEditing(false)}>Cancel</button>
            <button onClick={reset}>Reset to default</button>
          </>
        )}
      </PageHeader>
      <DisconnectedBanner summary={summary.data} />
      <ErrorMessage error={saveError} />
      <div className="widget-grid">
        {widgets.map((w, index) =>
          editing ? (
            <section
              key={w.kind}
              className={`card widget size-${w.size.toLowerCase()} ${w.visible ? '' : 'hidden-widget'}`}
            >
              <h2>{widgetTitles[w.kind]}</h2>
              <div className="widget-controls">
                <label>
                  <input type="checkbox" checked={w.visible} onChange={() => setDraft(toggleWidget(draft, w.kind))} />{' '}
                  Show
                </label>
                <label>
                  Size{' '}
                  <select
                    value={w.size}
                    onChange={(e) => setDraft(resizeWidget(draft, w.kind, e.target.value as WidgetSize))}
                  >
                    <option>Small</option>
                    <option>Medium</option>
                    <option>Large</option>
                  </select>
                </label>
                <button
                  aria-label={`Move ${widgetTitles[w.kind]} up`}
                  onClick={() => setDraft(moveWidget(draft, index, -1))}
                >
                  ↑
                </button>
                <button
                  aria-label={`Move ${widgetTitles[w.kind]} down`}
                  onClick={() => setDraft(moveWidget(draft, index, 1))}
                >
                  ↓
                </button>
              </div>
            </section>
          ) : (
            w.visible && (
              <section
                key={w.kind}
                className={`card widget size-${w.size.toLowerCase()}`}
                aria-labelledby={`w-${w.kind}`}
              >
                <h2 id={`w-${w.kind}`}>{widgetTitles[w.kind]}</h2>
                {renderWidget(w.kind, summary.data!)}
              </section>
            )
          ),
        )}
      </div>
    </>
  );
}
