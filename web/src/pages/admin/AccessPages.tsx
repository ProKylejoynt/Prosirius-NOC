import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { api } from '../../api/client';
import type {
  Customer,
  GroupMapping,
  LocalAccount,
  Paged,
  RolePermissions,
  UserDetail,
  UserSummary,
} from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import {
  ErrorMessage,
  Field,
  Loading,
  PageHeader,
  StatusBadge,
  formatUtc,
  humanise,
  useLoad,
} from '../../components/Common';

const roles = ['SystemAdministrator', 'NocManager', 'SeniorNocEngineer', 'NocEngineer', 'ReadOnlyUser', 'CustomerUser'];

export function AccessPage() {
  const users = useLoad(() => api.get<Paged<UserSummary>>('/api/access/users?pageSize=200'), []);
  return (
    <>
      <PageHeader title="Users and access" />
      <p className="muted">
        Users appear after their first sign-in. Effective roles combine Entra group mappings with the application-level
        assignments shown here. Customer access is granted per customer.
      </p>
      <p>
        <Link to="/admin/access/groups">Entra group mappings</Link> ·{' '}
        <Link to="/admin/access/matrix">Permission matrix</Link> · <Link to="/admin/access/local">Local accounts</Link>
      </p>
      <ErrorMessage error={users.error} />
      {!users.data ? (
        <Loading />
      ) : (
        <table className="table">
          <thead>
            <tr>
              <th scope="col">User</th>
              <th scope="col">App-level roles</th>
              <th scope="col">Customers</th>
              <th scope="col">Last sign-in</th>
              <th scope="col">State</th>
            </tr>
          </thead>
          <tbody>
            {users.data.items.map((u) => (
              <tr key={u.id}>
                <td>
                  <Link to={`/admin/access/users/${u.id}`}>{u.displayName}</Link>
                  <div className="muted small">{u.userPrincipalName}</div>
                </td>
                <td>{u.roles.map(humanise).join(', ') || '—'}</td>
                <td>{u.allCustomersAccess ? 'All customers (explicit grant)' : u.customerCount}</td>
                <td>{formatUtc(u.lastLoginUtc)}</td>
                <td>
                  <StatusBadge
                    state={u.isDisabled ? 'Denied' : 'Available'}
                    label={u.isDisabled ? 'Disabled' : 'Active'}
                  />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}

export function UserDetailPage() {
  const { id = '' } = useParams();
  const { me } = useAuth();
  const user = useLoad(() => api.get<UserDetail>(`/api/access/users/${id}`), [id]);
  const customers = useLoad(() => api.get<Paged<Customer>>('/api/customers?pageSize=200'), []);
  const [error, setError] = useState<unknown>(null);
  const [message, setMessage] = useState<string | null>(null);

  if (user.error) return <ErrorMessage error={user.error} />;
  if (!user.data) return <Loading />;
  const u = user.data;
  const isSelf = me?.userId === u.id;

  async function run(action: () => Promise<unknown>, done: string) {
    setError(null);
    setMessage(null);
    try {
      await action();
      setMessage(done);
      user.reload();
    } catch (e) {
      setError(e);
    }
  }

  function toggleRole(role: string) {
    const next = u.roles.includes(role) ? u.roles.filter((r) => r !== role) : [...u.roles, role];
    void run(() => api.put(`/api/access/users/${u.id}/roles`, { roles: next }), 'Roles updated.');
  }

  function toggleCustomer(customerId: string) {
    const assigned = u.customers.filter((c) => c.visibleToYou).map((c) => c.customerId);
    const next = assigned.includes(customerId) ? assigned.filter((c) => c !== customerId) : [...assigned, customerId];
    void run(
      () => api.put(`/api/access/users/${u.id}/customers`, { customerIds: next }),
      'Customer assignments updated.',
    );
  }

  return (
    <>
      <nav className="breadcrumb" aria-label="Breadcrumb">
        <Link to="/admin/access">Users and access</Link> › {u.displayName}
      </nav>
      <PageHeader title={u.displayName} />
      {isSelf && <p className="notice">You cannot change your own roles, customer scope or account state.</p>}
      <ErrorMessage error={error} />
      {message && <p role="status">{message}</p>}
      <section className="card">
        <h2>Application-level fixed roles</h2>
        <fieldset disabled={isSelf}>
          <legend className="sr-only">Roles</legend>
          {roles.map((r) => (
            <label key={r} className="check">
              <input type="checkbox" checked={u.roles.includes(r)} onChange={() => toggleRole(r)} /> {humanise(r)}
            </label>
          ))}
        </fieldset>
      </section>
      <section className="card">
        <h2>Customer assignments</h2>
        {u.customers.some((c) => !c.visibleToYou) && (
          <p className="muted">
            This user also has customers outside your scope; they are not shown and are left unchanged.
          </p>
        )}
        <fieldset disabled={isSelf}>
          <legend className="sr-only">Customers</legend>
          {customers.data?.items.map((c) => (
            <label key={c.id} className="check">
              <input
                type="checkbox"
                checked={u.customers.some((a) => a.customerId === c.id)}
                onChange={() => toggleCustomer(c.id)}
              />{' '}
              {c.name} ({c.code})
            </label>
          ))}
        </fieldset>
      </section>
      <section className="card">
        <h2>Account</h2>
        <fieldset disabled={isSelf}>
          <legend className="sr-only">Account flags</legend>
          <label className="check">
            <input
              type="checkbox"
              checked={u.allCustomersAccess}
              onChange={() =>
                void run(
                  () =>
                    api.put(`/api/access/users/${u.id}/account`, {
                      allCustomersAccess: !u.allCustomersAccess,
                      isDisabled: u.isDisabled,
                    }),
                  'Account updated.',
                )
              }
            />{' '}
            All-customers access (explicit, audited; never for Customer User)
          </label>
          <label className="check">
            <input
              type="checkbox"
              checked={u.isDisabled}
              onChange={() =>
                void run(
                  () =>
                    api.put(`/api/access/users/${u.id}/account`, {
                      allCustomersAccess: u.allCustomersAccess,
                      isDisabled: !u.isDisabled,
                    }),
                  'Account updated.',
                )
              }
            />{' '}
            Disabled
          </label>
        </fieldset>
      </section>
    </>
  );
}

export function GroupMappingsPage() {
  const mappings = useLoad(() => api.get<GroupMapping[]>('/api/access/group-mappings'), []);
  const [groupId, setGroupId] = useState('');
  const [role, setRole] = useState('ReadOnlyUser');
  const [description, setDescription] = useState('');
  const [error, setError] = useState<unknown>(null);

  async function add(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    try {
      await api.post('/api/access/group-mappings', { groupObjectId: groupId, role, description });
      setGroupId('');
      setDescription('');
      mappings.reload();
    } catch (err) {
      setError(err);
    }
  }

  async function remove(id: string) {
    setError(null);
    try {
      await api.del(`/api/access/group-mappings/${id}`);
      mappings.reload();
    } catch (err) {
      setError(err);
    }
  }

  return (
    <>
      <nav className="breadcrumb" aria-label="Breadcrumb">
        <Link to="/admin/access">Users and access</Link> › Entra group mappings
      </nav>
      <PageHeader title="Entra group mappings" />
      <form className="card form" onSubmit={add}>
        <Field
          label="Entra group object id"
          name="groupObjectId"
          value={groupId}
          onChange={setGroupId}
          required
          maxLength={64}
        />
        <label className="field">
          <span>Fixed role *</span>
          <select value={role} onChange={(e) => setRole(e.target.value)}>
            {roles.map((r) => (
              <option key={r} value={r}>
                {humanise(r)}
              </option>
            ))}
          </select>
        </label>
        <Field label="Description" name="description" value={description} onChange={setDescription} maxLength={200} />
        <button className="primary" type="submit">
          Add mapping
        </button>
      </form>
      <ErrorMessage error={error ?? mappings.error} />
      <table className="table">
        <thead>
          <tr>
            <th scope="col">Group object id</th>
            <th scope="col">Role</th>
            <th scope="col">Description</th>
            <th scope="col">Actions</th>
          </tr>
        </thead>
        <tbody>
          {mappings.data?.map((m) => (
            <tr key={m.id}>
              <td>
                <code>{m.groupObjectId}</code>
              </td>
              <td>{humanise(m.role)}</td>
              <td>{m.description ?? '—'}</td>
              <td>
                {m.isBootstrap ? (
                  <span className="muted">From configuration</span>
                ) : (
                  <button onClick={() => void remove(m.id)}>Remove</button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

const privileged = new Set([
  'IntegrationsManage',
  'SecretsManage',
  'RemoteActionsExecute',
  'TicketsCreate',
  'BackupsManage',
  'UpdatesManage',
]);

export function PermissionMatrixPage() {
  const { can } = useAuth();
  const matrix = useLoad(() => api.get<RolePermissions[]>('/api/access/permission-matrix'), []);
  const [error, setError] = useState<unknown>(null);
  const editable = can('RolePermissionsManage');

  if (!matrix.data) return matrix.error ? <ErrorMessage error={matrix.error} /> : <Loading />;
  const allPermissions = matrix.data[0]?.assignablePermissions ?? [];

  async function toggle(row: RolePermissions, permission: string) {
    const next = row.permissions.includes(permission)
      ? row.permissions.filter((p) => p !== permission)
      : [...row.permissions, permission];
    if (
      privileged.has(permission) &&
      !row.permissions.includes(permission) &&
      !window.confirm(`Grant privileged permission ${permission} to every ${row.displayName}?`)
    )
      return;
    setError(null);
    try {
      await api.put(`/api/access/permission-matrix/${row.role}`, { permissions: next });
      matrix.reload();
    } catch (e) {
      setError(e);
    }
  }

  return (
    <>
      <nav className="breadcrumb" aria-label="Breadcrumb">
        <Link to="/admin/access">Users and access</Link> › Permission matrix
      </nav>
      <PageHeader title="Fixed-role permission matrix" />
      <p className="notice">
        Conservative defaults, pending formal approval (docs/security/permission-matrix.md). Privileged permissions
        (marked ★) are granted to no role by default. Customer User can never receive internal permissions.
      </p>
      <ErrorMessage error={error} />
      <div className="scroll-x">
        <table className="table matrix">
          <thead>
            <tr>
              <th scope="col">Permission</th>
              {matrix.data.map((r) => (
                <th scope="col" key={r.role}>
                  {r.displayName}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {allPermissions.map((p) => (
              <tr key={p}>
                <th scope="row">
                  {humanise(p)}
                  {privileged.has(p) ? ' ★' : ''}
                </th>
                {matrix.data!.map((r) => (
                  <td key={r.role}>
                    {r.assignablePermissions.includes(p) ? (
                      <input
                        type="checkbox"
                        aria-label={`${humanise(p)} for ${r.displayName}`}
                        checked={r.permissions.includes(p)}
                        disabled={!editable}
                        onChange={() => void toggle(r, p)}
                      />
                    ) : (
                      <span className="muted" title="Never assignable to this role">
                        n/a
                      </span>
                    )}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  );
}

export function LocalAccountsPage() {
  const { status } = useAuth();
  const accounts = useLoad(() => api.get<LocalAccount[]>('/api/access/local-accounts'), []);
  const [userName, setUserName] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [temporaryPassword, setTemporaryPassword] = useState('');
  const [resetFor, setResetFor] = useState<LocalAccount | null>(null);
  const [resetPassword, setResetPassword] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [message, setMessage] = useState<string | null>(null);

  if (status && !status.localAccountsEnabled) {
    return (
      <>
        <PageHeader title="Local accounts" />
        <p className="notice">Local accounts are disabled (Authentication:LocalAccounts:Enabled).</p>
      </>
    );
  }

  async function run(action: () => Promise<unknown>, done: string) {
    setError(null);
    setMessage(null);
    try {
      await action();
      setMessage(done);
      accounts.reload();
    } catch (err) {
      setError(err);
    }
  }

  return (
    <>
      <PageHeader title="Local accounts" />
      <p className="muted">
        Username and password accounts held by this application. Passwords you set here are temporary: the user must
        choose their own at first sign-in. Assign roles and customers on the user's page after creating the account.
      </p>
      <ErrorMessage error={error} />
      {message && <p role="status">{message}</p>}
      <form
        className="card form"
        onSubmit={(e) => {
          e.preventDefault();
          void run(async () => {
            await api.post('/api/access/local-accounts', { userName, displayName, temporaryPassword });
            setUserName('');
            setDisplayName('');
            setTemporaryPassword('');
          }, 'Local account created. Give the user the temporary password through a separate, secure channel.');
        }}
      >
        <h2>New local account</h2>
        <Field label="User name" name="newUserName" value={userName} onChange={setUserName} required maxLength={64} />
        <Field
          label="Display name"
          name="newDisplayName"
          value={displayName}
          onChange={setDisplayName}
          required
          maxLength={200}
        />
        <Field
          label="Temporary password (at least 12 characters)"
          name="newTemporaryPassword"
          type="password"
          value={temporaryPassword}
          onChange={setTemporaryPassword}
          required
          maxLength={128}
          autoComplete="new-password"
        />
        <button className="primary" type="submit">
          Create account
        </button>
      </form>
      {resetFor && (
        <form
          className="card form"
          onSubmit={(e) => {
            e.preventDefault();
            void run(async () => {
              await api.post(`/api/access/local-accounts/${resetFor.userId}/reset-password`, {
                temporaryPassword: resetPassword,
              });
              setResetFor(null);
              setResetPassword('');
            }, 'Password reset. Existing sessions for that user have ended.');
          }}
        >
          <h2>Reset password for {resetFor.userName}</h2>
          <Field
            label="New temporary password"
            name="resetPassword"
            type="password"
            value={resetPassword}
            onChange={setResetPassword}
            required
            maxLength={128}
            autoComplete="new-password"
          />
          <button className="primary" type="submit">
            Reset password
          </button>
          <button type="button" onClick={() => setResetFor(null)}>
            Cancel
          </button>
        </form>
      )}
      {!accounts.data ? (
        <Loading />
      ) : accounts.data.length === 0 ? (
        <p className="notice">No local accounts yet.</p>
      ) : (
        <table className="table">
          <thead>
            <tr>
              <th scope="col">User name</th>
              <th scope="col">Display name</th>
              <th scope="col">Roles</th>
              <th scope="col">State</th>
              <th scope="col">Last sign-in</th>
              <th scope="col">Actions</th>
            </tr>
          </thead>
          <tbody>
            {accounts.data.map((a) => (
              <tr key={a.userId}>
                <td>{a.userName}</td>
                <td>
                  <Link to={`/admin/access/users/${a.userId}`}>{a.displayName}</Link>
                </td>
                <td>{a.roles.map(humanise).join(', ') || '—'}</td>
                <td>
                  {a.isDisabled ? (
                    <StatusBadge state="Denied" label="Disabled" />
                  ) : a.isLockedOut ? (
                    <StatusBadge state="Warning" label="Locked out" />
                  ) : a.mustChangePassword ? (
                    <StatusBadge state="Unknown" label="Temporary password" />
                  ) : (
                    <StatusBadge state="Available" label="Active" />
                  )}
                </td>
                <td>{formatUtc(a.lastLoginUtc)}</td>
                <td>
                  <button type="button" onClick={() => setResetFor(a)}>
                    Reset password
                  </button>{' '}
                  {a.isLockedOut && (
                    <button
                      type="button"
                      onClick={() =>
                        void run(
                          () => api.post(`/api/access/local-accounts/${a.userId}/unlock`),
                          `${a.userName} unlocked.`,
                        )
                      }
                    >
                      Unlock
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}
