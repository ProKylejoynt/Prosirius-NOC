import { useState, type ReactNode } from 'react';
import { BrowserRouter, NavLink, Navigate, Route, Routes } from 'react-router';
import { AuthProvider, useAuth } from './auth/AuthContext';
import { ErrorMessage, Loading } from './components/Common';
import { DashboardPage } from './dashboard/DashboardPage';
import { NocPage } from './dashboard/NocPage';
import {
  AccessPage,
  GroupMappingsPage,
  LocalAccountsPage,
  PermissionMatrixPage,
  UserDetailPage,
} from './pages/admin/AccessPages';
import { CustomerDetailPage, CustomersPage, RoomDetailPage, SiteDetailPage } from './pages/admin/HierarchyPages';
import { IntegrationDetailPage } from './pages/admin/IntegrationDetailPage';
import { AuditPage, IntegrationsPage, SettingsPage, SystemStatusPage } from './pages/admin/OperationsPages';
import { SecretsPage } from './pages/admin/SecretsPage';
import { AlarmsPage, MonitoringRecordPage, MonitoringRecordsPage } from './pages/monitoring/MonitoringPages';
import { ChangePasswordPage, LocalSignInForm } from './pages/account/PasswordPages';

export function SignInPage() {
  const { status, branding, devSignIn } = useAuth();
  const [error, setError] = useState<unknown>(null);
  if (!status) return <Loading />;
  const failed = new URLSearchParams(window.location.search).get('signin') === 'failed';

  return (
    <main className="signin">
      <div className="card signin-card">
        <h1>{branding.productName}</h1>
        <p className="muted">{branding.organisationName} network operations centre</p>
        {failed && <p className="error">Sign-in failed. Try again or contact an administrator.</p>}
        {status.mode === 'Entra' && (
          <a className="button primary" href="/auth/login">
            Sign in with Microsoft
          </a>
        )}
        {status.mode === 'NotConfigured' && !status.localAccountsEnabled && (
          <div className="notice" role="status">
            <strong>Sign-in is not configured.</strong>
            <p>{status.message}</p>
          </div>
        )}
        {status.localAccountsEnabled && <LocalSignInForm />}
        {status.mode === 'NotConfigured' && status.localAccountsEnabled && (
          <p className="muted small" role="status">
            {status.message}
          </p>
        )}
        {status.mode === 'DevelopmentTest' && (
          <div className="dev-signin">
            <p className="dev-warning" role="alert">
              {status.message}
            </p>
            <ul>
              {status.developmentUsers?.map((u) => (
                <li key={u.key}>
                  <button
                    onClick={() => {
                      setError(null);
                      devSignIn(u.key).catch(setError);
                    }}
                  >
                    Sign in as {u.displayName}
                  </button>
                </li>
              ))}
            </ul>
            <ErrorMessage error={error} />
          </div>
        )}
      </div>
    </main>
  );
}

function Shell({ children }: { children: ReactNode }) {
  const { me, branding, status, can, signOut } = useAuth();
  return (
    <div className="theme-standard app">
      <a className="skip-link" href="#main">
        Skip to content
      </a>
      {status?.mode === 'DevelopmentTest' && (
        <div className="dev-banner" role="note">
          DEVELOPMENT TEST MODE — test identities, not for production
        </div>
      )}
      <header className="topbar">
        <span className="brand">{branding.productName}</span>
        <nav aria-label="Main">
          <NavLink to="/" end>
            Dashboard
          </NavLink>
          <NavLink to="/noc">NOC view</NavLink>
          {can('DashboardView') && <NavLink to="/monitoring">Devices</NavLink>}
          {can('DashboardView') && <NavLink to="/alarms">Alarms</NavLink>}
          {can('HierarchyView') && <NavLink to="/admin/customers">Customers</NavLink>}
          {can('IntegrationsView') && <NavLink to="/admin/integrations">Integrations</NavLink>}
          {can('SecretsManage') && <NavLink to="/admin/secrets">Secrets</NavLink>}
          {can('UsersManage') && <NavLink to="/admin/access">Access</NavLink>}
          {can('SettingsManage') && <NavLink to="/admin/settings">Settings</NavLink>}
          {can('AuditView') && <NavLink to="/admin/audit">Audit</NavLink>}
          {can('SystemHealthView') && <NavLink to="/admin/system">System</NavLink>}
        </nav>
        <span className="user">
          <span title={me?.roles.join(', ')}>{me?.displayName}</span>
          {me?.authenticationMethod === 'local' && <NavLink to="/account/password">Change password</NavLink>}
          <button onClick={() => void signOut()}>Sign out</button>
        </span>
      </header>
      <main id="main" className="content" tabIndex={-1}>
        {me && me.roles.length === 0 && (
          <p className="notice" role="status">
            You are signed in but have no NOC role yet. An administrator must map your Entra group or assign a role.
          </p>
        )}
        {children}
      </main>
    </div>
  );
}

function AppRoutes() {
  const { loading, me } = useAuth();
  if (loading) return <Loading />;
  if (!me) return <SignInPage />;
  if (me.mustChangePassword) return <ChangePasswordPage forced />;
  return (
    <Routes>
      <Route path="/noc" element={<NocPage />} />
      <Route
        path="*"
        element={
          <Shell>
            <Routes>
              <Route path="/" element={<DashboardPage />} />
              <Route path="/admin/customers" element={<CustomersPage />} />
              <Route path="/admin/customers/:id" element={<CustomerDetailPage />} />
              <Route path="/admin/sites/:id" element={<SiteDetailPage />} />
              <Route path="/admin/rooms/:id" element={<RoomDetailPage />} />
              <Route path="/monitoring" element={<MonitoringRecordsPage />} />
              <Route path="/monitoring/records/:id" element={<MonitoringRecordPage />} />
              <Route path="/alarms" element={<AlarmsPage />} />
              <Route path="/admin/integrations" element={<IntegrationsPage />} />
              <Route path="/admin/integrations/:id" element={<IntegrationDetailPage />} />
              <Route path="/admin/secrets" element={<SecretsPage />} />
              <Route path="/admin/access" element={<AccessPage />} />
              <Route path="/admin/access/users/:id" element={<UserDetailPage />} />
              <Route path="/admin/access/groups" element={<GroupMappingsPage />} />
              <Route path="/admin/access/matrix" element={<PermissionMatrixPage />} />
              <Route path="/admin/access/local" element={<LocalAccountsPage />} />
              <Route path="/account/password" element={<ChangePasswordPage />} />
              <Route path="/admin/settings" element={<SettingsPage />} />
              <Route path="/admin/audit" element={<AuditPage />} />
              <Route path="/admin/system" element={<SystemStatusPage />} />
              <Route path="*" element={<Navigate to="/" replace />} />
            </Routes>
          </Shell>
        }
      />
    </Routes>
  );
}

export function App() {
  return (
    <AuthProvider>
      <BrowserRouter>
        <AppRoutes />
      </BrowserRouter>
    </AuthProvider>
  );
}
