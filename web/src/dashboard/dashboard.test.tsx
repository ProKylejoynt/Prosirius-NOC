import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import type { DashboardSummary, WidgetPlacement } from '../api/types';
import { StatusBadge } from '../components/Common';
import { completeLayout, moveWidget, nextViewIndex, resizeWidget, toggleWidget } from './layout';
import { DisconnectedBanner, renderWidget } from './Widgets';

const notConfigured = { state: 'NotConfigured' as const, reason: 'No verified monitoring connector is configured.' };

const emptySummary: DashboardSummary = {
  generatedUtc: '2026-12-08T08:00:00Z',
  totals: { customers: 2, sites: 3, rooms: 4, devices: 5 },
  deviceStatus: {
    availability: notConfigured,
    online: null,
    offline: null,
    warning: null,
    unknown: null,
    monitoringRecords: 0,
    oldestCurrentSyncUtc: null,
  },
  alarms: { availability: notConfigured, critical: null, warning: null, information: null },
  openTicketReferences: { state: 'NotConfigured', reason: 'Zoho Desk integration is not configured.' },
  customerAvailability: { state: 'NotConfigured', reason: 'Availability history is not configured.' },
  recentEvents: notConfigured,
  assignedIncidents: { state: 'NotConfigured', reason: 'Zoho Desk integration is not configured.' },
  platforms: [
    {
      typeKey: 'utelogy',
      displayName: 'Utelogy Cloud',
      implementationStatus: 'AwaitingVerifiedDocumentation',
      instances: 0,
      enabled: 0,
      health: 'NotConfigured',
      lastSuccessUtc: null,
      message: 'Not configured — awaiting verified vendor documentation.',
    },
  ],
};

function renderKind(kind: Parameters<typeof renderWidget>[0], summary = emptySummary) {
  return render(<MemoryRouter>{renderWidget(kind, summary)}</MemoryRouter>);
}

describe('dashboard widgets with no configured connector', () => {
  it.each([
    'DeviceStatusCounts',
    'CriticalAlarms',
    'CustomerAvailability',
    'OpenTicketReferences',
    'AssignedIncidents',
    'RecentEvents',
  ] as const)('%s shows a not-configured notice and no fabricated numbers', (kind) => {
    const { container } = renderKind(kind);
    expect(screen.getByText('Not configured')).toBeInTheDocument();
    expect(container.querySelector('.metric-value')).toBeNull();
    expect(container.textContent).not.toMatch(/\b0\b/);
  });

  it('shows hierarchy totals because they come from manually entered records', () => {
    renderKind('HierarchyTotals');
    expect(screen.getByText('Customers').previousSibling).toHaveTextContent('2');
    expect(screen.getByText('Device records').previousSibling).toHaveTextContent('5');
  });

  it('lists every platform with a truthful status', () => {
    renderKind('PlatformConnectivity');
    expect(screen.getByText('Utelogy Cloud')).toBeInTheDocument();
    expect(screen.getByText('Not configured')).toBeInTheDocument();
    expect(screen.getByText(/awaiting verified vendor documentation/)).toBeInTheDocument();
  });

  it('shows a critical tile only when the server reports critical counts', () => {
    const live: DashboardSummary = {
      ...emptySummary,
      deviceStatus: {
        availability: { state: 'Available', reason: null },
        online: 4,
        offline: 0,
        warning: 1,
        unknown: 0,
        critical: 2,
        monitoringRecords: 7,
        oldestCurrentSyncUtc: '2026-12-08T07:59:00Z',
      },
    };
    renderKind('DeviceStatusCounts', live);
    expect(screen.getByText('Critical').previousSibling).toHaveTextContent('2');
    expect(screen.getByText(/derived from its active alerts/)).toBeInTheDocument();
  });

  it('shows live counts only when the server marks them available', () => {
    const live: DashboardSummary = {
      ...emptySummary,
      deviceStatus: {
        availability: { state: 'Available', reason: null },
        online: 7,
        offline: 1,
        warning: 2,
        unknown: 3,
        monitoringRecords: 13,
        oldestCurrentSyncUtc: '2026-12-08T07:59:00Z',
      },
    };
    renderKind('DeviceStatusCounts', live);
    expect(screen.getByText('Online').previousSibling).toHaveTextContent('7');
    expect(screen.getByText('Unknown / stale').previousSibling).toHaveTextContent('3');
  });
});

describe('disconnected banner', () => {
  it('warns when an enabled platform is disconnected and stays hidden otherwise', () => {
    const { container } = render(<DisconnectedBanner summary={emptySummary} />);
    expect(container).toBeEmptyDOMElement();
    const down: DashboardSummary = {
      ...emptySummary,
      platforms: [
        {
          typeKey: 'utelogy',
          displayName: 'Utelogy Cloud',
          implementationStatus: 'ImplementedNotLiveVerified',
          instances: 1,
          enabled: 1,
          health: 'Disconnected',
          lastSuccessUtc: null,
          message: 'Last poll failed.',
        },
      ],
    };
    render(<DisconnectedBanner summary={down} />);
    expect(screen.getByRole('alert')).toHaveTextContent(/Monitoring platform disconnected: Utelogy Cloud/);
  });
});

describe('status badges', () => {
  it('never rely on colour alone', () => {
    render(<StatusBadge state="Critical" />);
    const badge = screen.getByText(/Critical/);
    expect(badge.textContent).toContain('✕');
    expect(badge.textContent).toContain('Critical');
  });
});

describe('layout customisation', () => {
  const base: WidgetPlacement[] = [
    { kind: 'CriticalAlarms', size: 'Large', visible: true },
    { kind: 'RecentEvents', size: 'Small', visible: true },
  ];

  it('moves widgets within bounds', () => {
    expect(moveWidget(base, 1, -1).map((w) => w.kind)).toEqual(['RecentEvents', 'CriticalAlarms']);
    expect(moveWidget(base, 0, -1)).toBe(base);
    expect(moveWidget(base, 1, 1)).toBe(base);
  });

  it('toggles and resizes a single widget', () => {
    expect(toggleWidget(base, 'RecentEvents')[1]!.visible).toBe(false);
    expect(resizeWidget(base, 'CriticalAlarms', 'Small')[0]!.size).toBe('Small');
  });

  it('completes a partial layout with every widget exactly once', () => {
    const complete = completeLayout([...base, { kind: 'CriticalAlarms', size: 'Small', visible: true }]);
    expect(complete).toHaveLength(9);
    expect(new Set(complete.map((w) => w.kind)).size).toBe(9);
    expect(complete.find((w) => w.kind === 'HierarchyTotals')?.visible).toBe(false);
  });
});

describe('large-screen rotation', () => {
  it('wraps around and tolerates empty playlists', () => {
    expect(nextViewIndex(0, 5)).toBe(1);
    expect(nextViewIndex(4, 5)).toBe(0);
    expect(nextViewIndex(3, 0)).toBe(0);
  });
});
