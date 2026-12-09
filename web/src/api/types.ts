// Types mirror the server DTOs. Values that the server cannot verify are null and carry an Availability state.

export type AvailabilityState = 'Available' | 'NotConfigured' | 'Unavailable';

export interface Availability {
  state: AvailabilityState;
  reason: string | null;
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface AuthStatus {
  mode: 'NotConfigured' | 'Entra' | 'DevelopmentTest';
  environment: string;
  isAuthenticated: boolean;
  localAccountsEnabled: boolean;
  developmentUsers: { key: string; displayName: string }[] | null;
  message: string | null;
}

export interface Me {
  userId: string | null;
  displayName: string;
  roles: string[];
  permissions: string[];
  allCustomers: boolean;
  assignedCustomerCount: number;
  authenticationMethod: string | null;
  mustChangePassword: boolean;
}

export interface LocalAccount {
  userId: string;
  userName: string;
  displayName: string;
  isDisabled: boolean;
  mustChangePassword: boolean;
  isLockedOut: boolean;
  passwordChangedUtc: string;
  lastLoginUtc: string | null;
  roles: string[];
}

export interface Branding {
  productName: string;
  organisationName: string;
  primaryColour: string;
  accentColour: string;
}

export interface Customer {
  id: string;
  name: string;
  code: string;
  isActive: boolean;
  notes: string | null;
  timeZoneId: string;
  siteCount: number;
  updatedUtc: string;
}

export interface Site {
  id: string;
  customerId: string;
  name: string;
  address: string | null;
  notes: string | null;
  roomCount: number;
}

export interface Room {
  id: string;
  customerId: string;
  siteId: string;
  name: string;
  floor: string | null;
  notes: string | null;
  deviceCount: number;
}

export interface Device {
  id: string;
  customerId: string;
  siteId: string;
  roomId: string;
  name: string;
  manufacturer: string | null;
  model: string | null;
  serialNumber: string | null;
  category: string | null;
  notes: string | null;
  origin: 'Manual' | 'Discovered';
}

export interface PlatformStatus {
  typeKey: string;
  displayName: string;
  implementationStatus: string;
  instances: number;
  enabled: number;
  health: string;
  lastSuccessUtc: string | null;
  message: string;
}

export interface DashboardSummary {
  generatedUtc: string;
  totals: { customers: number; sites: number; rooms: number; devices: number };
  deviceStatus: {
    availability: Availability;
    online: number | null;
    offline: number | null;
    warning: number | null;
    unknown: number | null;
    /** Present for platforms whose status distinguishes critical faults (e.g. Utelogy alert-derived status). */
    critical?: number | null;
    monitoringRecords: number;
    oldestCurrentSyncUtc: string | null;
  };
  alarms: { availability: Availability; critical: number | null; warning: number | null; information: number | null };
  openTicketReferences: Availability;
  customerAvailability: Availability;
  recentEvents: Availability;
  assignedIncidents: Availability;
  platforms: PlatformStatus[];
}

export const widgetKinds = [
  'CustomerSiteSearch',
  'HierarchyTotals',
  'DeviceStatusCounts',
  'CriticalAlarms',
  'PlatformConnectivity',
  'CustomerAvailability',
  'OpenTicketReferences',
  'AssignedIncidents',
  'RecentEvents',
] as const;
export type WidgetKind = (typeof widgetKinds)[number];
export type WidgetSize = 'Small' | 'Medium' | 'Large';

export interface WidgetPlacement {
  kind: WidgetKind;
  size: WidgetSize;
  visible: boolean;
}

export interface Layout {
  kind: 'Standard' | 'Noc';
  widgets: WidgetPlacement[];
  isDefault: boolean;
}

export const nocViews = [
  'Overall',
  'CustomerMonitoring',
  'CriticalAlarms',
  'ActiveIncidents',
  'PlatformConnectivity',
] as const;
export type NocView = (typeof nocViews)[number];

export interface Playlist {
  id: string | null;
  name: string;
  intervalSeconds: number;
  views: NocView[];
}

export interface SearchHit {
  kind: 'customer' | 'site';
  id: string;
  customerId: string;
  name: string;
  detail: string | null;
}

export interface UserSummary {
  id: string;
  displayName: string;
  userPrincipalName: string | null;
  isDisabled: boolean;
  allCustomersAccess: boolean;
  lastLoginUtc: string | null;
  roles: string[];
  customerCount: number;
}

export interface UserDetail {
  id: string;
  displayName: string;
  userPrincipalName: string | null;
  isDisabled: boolean;
  allCustomersAccess: boolean;
  lastLoginUtc: string | null;
  roles: string[];
  customers: { customerId: string; name: string | null; visibleToYou: boolean }[];
}

export interface GroupMapping {
  id: string;
  groupObjectId: string;
  role: string;
  description: string | null;
  isBootstrap: boolean;
}

export interface RolePermissions {
  role: string;
  displayName: string;
  permissions: string[];
  assignablePermissions: string[];
}

export interface IntegrationType {
  key: string;
  displayName: string;
  kind: string;
  implementationStatus: string;
  evidenceDocument: string;
  capabilities: { category: string; support: string; evidence: string | null }[];
  supportsSourceLinks: boolean;
  verifiedActionCount: number;
  instanceCount: number;
  minimumPollingIntervalSeconds: number | null;
  fields: { key: string; displayName: string; appliesTo: string; evidence: string }[] | null;
  actions: { key: string; displayName: string; evidence: string }[] | null;
  severityRules: { sourceSeverity: string; severity: string; evidence: string }[] | null;
}

export interface IntegrationInstance {
  id: string;
  typeKey: string;
  name: string;
  isEnabled: boolean;
  hasCredential: boolean;
  pollingIntervalSeconds: number | null;
  healthState: string;
  lastSuccessUtc: string | null;
  lastAttemptUtc: string | null;
  consecutiveFailureCount: number;
  lastErrorSummary: string | null;
  statusMessage: string;
  credentialSecretId: string | null;
  settingsJson: string;
  nextRunUtc: string | null;
}

export interface AuditEvent {
  id: number;
  timestampUtc: string;
  actor: string;
  category: string;
  action: string;
  outcome: 'Success' | 'Failure' | 'Denied';
  targetType: string | null;
  targetId: string | null;
  customerId: string | null;
  correlationId: string | null;
  details: string | null;
}

export interface SystemStatus {
  version: string;
  environment: string;
  authenticationMode: string;
  databaseProvider: string;
  databaseReachable: boolean;
  startedUtc: string;
  uptimeSeconds: number;
  workingSetBytes: number;
  managedHeapBytes: number;
  processorTimeSeconds: number;
  processorCount: number;
  schedulerLastTickUtc: string | null;
  schedulerHealthy: boolean;
  recoveredFromUncleanStop: boolean;
  dataDiskFreeBytes: number | null;
  backupStatus: string;
  restoreTestStatus: string;
  connectors: ConnectorRunStats[] | null;
  runningPolls: string[] | null;
}

export interface ConnectorRunStats {
  instanceId: string;
  lastRunUtc: string;
  lastSucceeded: boolean;
  lastDurationMs: number;
  observed: number;
  updated: number;
  pendingDiscovery: number;
  alarmsOpened: number;
  alarmsCleared: number;
  totalRuns: number;
  failedRuns: number;
  lastError: string | null;
}

export interface AppSettings {
  defaultPollingIntervalSeconds: number;
  minimumPollingIntervalSeconds: number;
  maximumPollingIntervalSeconds: number;
}

export interface SecretMetadata {
  id: string;
  name: string;
  purpose: string;
  version: number;
  updatedUtc: string;
}

export interface ConnectionTestResult {
  succeeded: boolean;
  summary: string;
}

export interface DiscoveredTenant {
  sourceTenantId: string;
  displayName: string;
  mappingId: string | null;
}

export interface CustomerMapping {
  id: string;
  integrationInstanceId: string;
  customerId: string;
  customerName: string;
  sourceTenantReference: string;
  sourceTenantDisplayName: string | null;
  isVerified: boolean;
  verifiedUtc: string | null;
  pollingIntervalSeconds: number | null;
  monitoringRecords: number;
}

export interface JobExecution {
  id: string;
  startedUtc: string;
  finishedUtc: string | null;
  outcome: string;
  summary: string | null;
}

export interface DiscoveryChange {
  id: string;
  kind: 'Add' | 'Update' | 'Remove';
  sourceObjectId: string;
  sourceObjectKind: string;
  parentSourceObjectId: string | null;
  displayName: string;
  previousDisplayName: string | null;
  proposedAttributes: Record<string, string>;
  previousAttributes: Record<string, string> | null;
  decision: string;
}

export interface DiscoveryRun {
  id: string;
  integrationInstanceId: string;
  mappingId: string;
  customerId: string;
  sourceTenantId: string;
  status: 'PendingReview' | 'Applied' | 'Superseded' | 'Failed';
  startedUtc: string;
  appliedUtc: string | null;
  notes: string | null;
  additions: number;
  updates: number;
  removals: number;
  changes: DiscoveryChange[] | null;
}

export interface MonitoringRecord {
  id: string;
  customerId: string;
  customerName: string;
  sourcePlatform: string;
  platformDisplayName: string;
  integrationInstanceId: string;
  integrationInstanceName: string;
  sourceTenantId: string;
  sourceObjectId: string;
  sourceObjectKind: string;
  displayName: string;
  effectiveState: string;
  isCurrent: boolean;
  stateReason: string | null;
  sourceStateText: string | null;
  lastSuccessfulSyncUtc: string | null;
  pollingIntervalSeconds: number | null;
  activeAlarms: number;
  attributes: Record<string, string>;
  sourceLink: string | null;
}

export interface Alarm {
  id: string;
  customerId: string;
  customerName: string;
  monitoringRecordId: string;
  recordName: string;
  sourcePlatform: string;
  platformDisplayName: string;
  sourceAlarmId: string;
  severity: string;
  sourceSeverity: string;
  severityMappingEvidence: string;
  state: string;
  summary: string;
  raisedUtc: string;
  clearedUtc: string | null;
  clearedReason: string | null;
  acknowledgedAtSource: boolean;
  acknowledgedBy: string | null;
  acknowledgedUtc: string | null;
  isCurrent: boolean;
  canAcknowledge: boolean;
}

export interface StateChange {
  changedUtc: string;
  fromState: string;
  toState: string;
  sourceStateText: string | null;
}

export interface MonitoringRecordDetail {
  record: MonitoringRecord;
  alarms: Alarm[];
  fallbackHistory: StateChange[];
  sourceAlarmHistoryAvailable: boolean;
}

export interface SourceAlarmHistory {
  availability: string;
  message: string | null;
  fromUtc: string;
  toUtc: string;
  items: {
    sourceAlarmId: string;
    sourceSeverity: string;
    severity: string | null;
    summary: string;
    raisedUtc: string;
    clearedUtc: string | null;
    isActive: boolean;
    acknowledged: boolean;
  }[];
}

export interface SourceActionResult {
  succeeded: boolean;
  summary: string;
}
