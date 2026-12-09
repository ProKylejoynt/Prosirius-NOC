import {
  nocViews,
  widgetKinds,
  type NocView,
  type WidgetKind,
  type WidgetPlacement,
  type WidgetSize,
} from '../api/types';

export const widgetTitles: Record<WidgetKind, string> = {
  CustomerSiteSearch: 'Customer and site search',
  HierarchyTotals: 'Customers, sites and devices',
  DeviceStatusCounts: 'Online / offline / warning',
  CriticalAlarms: 'Critical alarms',
  PlatformConnectivity: 'Monitoring platform connectivity',
  CustomerAvailability: 'Customer availability',
  OpenTicketReferences: 'Open ticket references',
  AssignedIncidents: 'My assigned incidents',
  RecentEvents: 'Recent monitoring events',
};

export const nocViewTitles: Record<NocView, string> = {
  Overall: 'Overall NOC',
  CustomerMonitoring: 'Customer monitoring',
  CriticalAlarms: 'Critical alarms',
  ActiveIncidents: 'Active incidents',
  PlatformConnectivity: 'Platform connectivity',
};

/** Ensures every known widget appears exactly once; unknown kinds are dropped, missing ones appended hidden. */
export function completeLayout(widgets: WidgetPlacement[]): WidgetPlacement[] {
  const seen = new Set<WidgetKind>();
  const result: WidgetPlacement[] = [];
  for (const w of widgets) {
    if (widgetKinds.includes(w.kind) && !seen.has(w.kind)) {
      seen.add(w.kind);
      result.push(w);
    }
  }
  for (const kind of widgetKinds) {
    if (!seen.has(kind)) result.push({ kind, size: 'Medium', visible: false });
  }
  return result;
}

export function moveWidget(widgets: WidgetPlacement[], index: number, delta: -1 | 1): WidgetPlacement[] {
  const target = index + delta;
  if (target < 0 || target >= widgets.length) return widgets;
  const copy = [...widgets];
  const [item] = copy.splice(index, 1);
  copy.splice(target, 0, item!);
  return copy;
}

export function toggleWidget(widgets: WidgetPlacement[], kind: WidgetKind): WidgetPlacement[] {
  return widgets.map((w) => (w.kind === kind ? { ...w, visible: !w.visible } : w));
}

export function resizeWidget(widgets: WidgetPlacement[], kind: WidgetKind, size: WidgetSize): WidgetPlacement[] {
  return widgets.map((w) => (w.kind === kind ? { ...w, size } : w));
}

/** Next view index for the large-screen rotation; wraps around and tolerates an empty playlist. */
export function nextViewIndex(current: number, count: number): number {
  if (count <= 0) return 0;
  return (current + 1) % count;
}

export function isNocView(value: string): value is NocView {
  return (nocViews as readonly string[]).includes(value);
}
