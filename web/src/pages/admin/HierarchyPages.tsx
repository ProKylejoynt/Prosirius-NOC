import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { api } from '../../api/client';
import type { Customer, Device, Paged, Room, Site } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { ErrorMessage, Field, Loading, PageHeader, StatusBadge, useLoad } from '../../components/Common';

type FormValues = Record<string, string>;

/** Inline create/edit form for one hierarchy level. Validation errors come from the server. */
function EntityForm({
  fields,
  initial,
  submitLabel,
  onSubmit,
  onCancel,
}: {
  fields: { name: string; label: string; required?: boolean; maxLength?: number }[];
  initial: FormValues;
  submitLabel: string;
  onSubmit: (values: FormValues) => Promise<void>;
  onCancel?: () => void;
}) {
  const [values, setValues] = useState<FormValues>(initial);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await onSubmit(values);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="card form" onSubmit={submit}>
      {fields.map((f) => (
        <Field
          key={f.name}
          label={f.label}
          name={f.name}
          value={values[f.name] ?? ''}
          required={f.required}
          maxLength={f.maxLength}
          onChange={(v) => setValues({ ...values, [f.name]: v })}
        />
      ))}
      <ErrorMessage error={error} />
      <div className="inline">
        <button className="primary" type="submit" disabled={busy}>
          {submitLabel}
        </button>
        {onCancel && (
          <button type="button" onClick={onCancel}>
            Cancel
          </button>
        )}
      </div>
    </form>
  );
}

function DeleteButton({ label, url, onDeleted }: { label: string; url: string; onDeleted: () => void }) {
  const [error, setError] = useState<unknown>(null);
  async function remove() {
    if (!window.confirm(`Delete ${label}? This cannot be undone.`)) return;
    try {
      await api.del(url);
      onDeleted();
    } catch (e) {
      setError(e);
    }
  }
  return (
    <>
      <button className="danger" onClick={remove}>
        Delete
      </button>
      <ErrorMessage error={error} />
    </>
  );
}

const customerFields = [
  { name: 'name', label: 'Customer name', required: true, maxLength: 200 },
  { name: 'code', label: 'Customer code', required: true, maxLength: 32 },
  { name: 'timeZoneId', label: 'Time zone (IANA)', maxLength: 100 },
  { name: 'notes', label: 'Notes', maxLength: 1000 },
];

export function CustomersPage() {
  const { can } = useAuth();
  const [search, setSearch] = useState('');
  const [query, setQuery] = useState('');
  const [page, setPage] = useState(1);
  const [creating, setCreating] = useState(false);
  const navigate = useNavigate();
  const list = useLoad(
    () => api.get<Paged<Customer>>(`/api/customers?page=${page}&pageSize=25&search=${encodeURIComponent(query)}`),
    [page, query],
  );

  return (
    <>
      <PageHeader title="Customers">
        {can('CustomerCreate') && !creating && (
          <button className="primary" onClick={() => setCreating(true)}>
            Add customer
          </button>
        )}
      </PageHeader>
      {creating && (
        <EntityForm
          fields={customerFields}
          initial={{ timeZoneId: 'Africa/Johannesburg' }}
          submitLabel="Create customer"
          onCancel={() => setCreating(false)}
          onSubmit={async (v) => {
            const created = await api.post<Customer>('/api/customers', { ...v, isActive: true });
            navigate(`/admin/customers/${created.id}`);
          }}
        />
      )}
      <form
        className="inline"
        role="search"
        onSubmit={(e) => {
          e.preventDefault();
          setPage(1);
          setQuery(search);
        }}
      >
        <label className="sr-only" htmlFor="customer-search">
          Filter customers
        </label>
        <input
          id="customer-search"
          placeholder="Filter by name or code"
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        <button type="submit">Filter</button>
      </form>
      <ErrorMessage error={list.error} />
      {list.loading && !list.data ? (
        <Loading />
      ) : list.data && list.data.items.length === 0 ? (
        <p className="muted">
          No customers in your scope yet.{' '}
          {can('CustomerCreate') ? 'Add one with “Add customer”.' : 'Ask an administrator to assign customers to you.'}
        </p>
      ) : (
        list.data && (
          <>
            <table className="table">
              <thead>
                <tr>
                  <th scope="col">Name</th>
                  <th scope="col">Code</th>
                  <th scope="col">Sites</th>
                  <th scope="col">Status</th>
                </tr>
              </thead>
              <tbody>
                {list.data.items.map((c) => (
                  <tr key={c.id}>
                    <td>
                      <Link to={`/admin/customers/${c.id}`}>{c.name}</Link>
                    </td>
                    <td>{c.code}</td>
                    <td>{c.siteCount}</td>
                    <td>
                      <StatusBadge
                        state={c.isActive ? 'Available' : 'Disabled'}
                        label={c.isActive ? 'Active' : 'Inactive'}
                      />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            <Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.totalCount} onPage={setPage} />
          </>
        )
      )}
    </>
  );
}

export function Pager({
  page,
  pageSize,
  total,
  onPage,
}: {
  page: number;
  pageSize: number;
  total: number;
  onPage: (p: number) => void;
}) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  if (pages <= 1) return <p className="muted small">{total} item(s)</p>;
  return (
    <nav className="inline" aria-label="Pagination">
      <button disabled={page <= 1} onClick={() => onPage(page - 1)}>
        Previous
      </button>
      <span>
        Page {page} of {pages} ({total} items)
      </span>
      <button disabled={page >= pages} onClick={() => onPage(page + 1)}>
        Next
      </button>
    </nav>
  );
}

export function CustomerDetailPage() {
  const { id = '' } = useParams();
  const { can } = useAuth();
  const navigate = useNavigate();
  const [editing, setEditing] = useState(false);
  const [adding, setAdding] = useState(false);
  const customer = useLoad(() => api.get<Customer>(`/api/customers/${id}`), [id]);
  const sites = useLoad(() => api.get<Paged<Site>>(`/api/customers/${id}/sites?pageSize=200`), [id]);
  const manage = can('HierarchyManage');

  if (customer.error) return <ErrorMessage error={customer.error} />;
  if (!customer.data) return <Loading />;
  const c = customer.data;

  return (
    <>
      <nav className="breadcrumb" aria-label="Breadcrumb">
        <Link to="/admin/customers">Customers</Link> › {c.name}
      </nav>
      <PageHeader title={c.name}>
        {can('DataExport') && (
          <a className="button" href={`/api/customers/${c.id}/export`}>
            Export hierarchy (CSV)
          </a>
        )}
        {manage && !editing && <button onClick={() => setEditing(true)}>Edit customer</button>}
        {manage && (
          <DeleteButton label={c.name} url={`/api/customers/${c.id}`} onDeleted={() => navigate('/admin/customers')} />
        )}
      </PageHeader>
      {editing ? (
        <EntityForm
          fields={customerFields}
          initial={{ name: c.name, code: c.code, timeZoneId: c.timeZoneId, notes: c.notes ?? '' }}
          submitLabel="Save customer"
          onCancel={() => setEditing(false)}
          onSubmit={async (v) => {
            await api.put(`/api/customers/${c.id}`, { ...v, isActive: c.isActive });
            setEditing(false);
            customer.reload();
          }}
        />
      ) : (
        <dl className="card details">
          <dt>Code</dt>
          <dd>{c.code}</dd>
          <dt>Time zone</dt>
          <dd>{c.timeZoneId}</dd>
          <dt>Notes</dt>
          <dd>{c.notes ?? '—'}</dd>
        </dl>
      )}

      <PageHeader title="Sites">
        {manage && !adding && <button onClick={() => setAdding(true)}>Add site</button>}
      </PageHeader>
      {adding && (
        <EntityForm
          fields={[
            { name: 'name', label: 'Site name', required: true, maxLength: 200 },
            { name: 'address', label: 'Address', maxLength: 500 },
            { name: 'notes', label: 'Notes', maxLength: 1000 },
          ]}
          initial={{}}
          submitLabel="Create site"
          onCancel={() => setAdding(false)}
          onSubmit={async (v) => {
            await api.post(`/api/customers/${c.id}/sites`, v);
            setAdding(false);
            sites.reload();
          }}
        />
      )}
      <ErrorMessage error={sites.error} />
      {sites.data && sites.data.items.length === 0 && <p className="muted">No sites yet.</p>}
      {sites.data && sites.data.items.length > 0 && (
        <table className="table">
          <thead>
            <tr>
              <th scope="col">Site</th>
              <th scope="col">Address</th>
              <th scope="col">Rooms</th>
            </tr>
          </thead>
          <tbody>
            {sites.data.items.map((s) => (
              <tr key={s.id}>
                <td>
                  <Link to={`/admin/sites/${s.id}`}>{s.name}</Link>
                </td>
                <td>{s.address ?? '—'}</td>
                <td>{s.roomCount}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}

export function SiteDetailPage() {
  const { id = '' } = useParams();
  const { can } = useAuth();
  const navigate = useNavigate();
  const [editing, setEditing] = useState(false);
  const [adding, setAdding] = useState(false);
  const site = useLoad(() => api.get<Site>(`/api/sites/${id}`), [id]);
  const rooms = useLoad(() => api.get<Paged<Room>>(`/api/sites/${id}/rooms?pageSize=200`), [id]);
  const manage = can('HierarchyManage');

  if (site.error) return <ErrorMessage error={site.error} />;
  if (!site.data) return <Loading />;
  const s = site.data;

  return (
    <>
      <nav className="breadcrumb" aria-label="Breadcrumb">
        <Link to="/admin/customers">Customers</Link> › <Link to={`/admin/customers/${s.customerId}`}>Customer</Link> ›{' '}
        {s.name}
      </nav>
      <PageHeader title={s.name}>
        {manage && !editing && <button onClick={() => setEditing(true)}>Edit site</button>}
        {manage && (
          <DeleteButton
            label={s.name}
            url={`/api/sites/${s.id}`}
            onDeleted={() => navigate(`/admin/customers/${s.customerId}`)}
          />
        )}
      </PageHeader>
      {editing && (
        <EntityForm
          fields={[
            { name: 'name', label: 'Site name', required: true, maxLength: 200 },
            { name: 'address', label: 'Address', maxLength: 500 },
            { name: 'notes', label: 'Notes', maxLength: 1000 },
          ]}
          initial={{ name: s.name, address: s.address ?? '', notes: s.notes ?? '' }}
          submitLabel="Save site"
          onCancel={() => setEditing(false)}
          onSubmit={async (v) => {
            await api.put(`/api/sites/${s.id}`, v);
            setEditing(false);
            site.reload();
          }}
        />
      )}
      <PageHeader title="Rooms">
        {manage && !adding && <button onClick={() => setAdding(true)}>Add room</button>}
      </PageHeader>
      {adding && (
        <EntityForm
          fields={[
            { name: 'name', label: 'Room name', required: true, maxLength: 200 },
            { name: 'floor', label: 'Floor', maxLength: 100 },
            { name: 'notes', label: 'Notes', maxLength: 1000 },
          ]}
          initial={{}}
          submitLabel="Create room"
          onCancel={() => setAdding(false)}
          onSubmit={async (v) => {
            await api.post(`/api/sites/${s.id}/rooms`, v);
            setAdding(false);
            rooms.reload();
          }}
        />
      )}
      <ErrorMessage error={rooms.error} />
      {rooms.data && rooms.data.items.length === 0 && <p className="muted">No rooms yet.</p>}
      {rooms.data && rooms.data.items.length > 0 && (
        <table className="table">
          <thead>
            <tr>
              <th scope="col">Room</th>
              <th scope="col">Floor</th>
              <th scope="col">Devices</th>
            </tr>
          </thead>
          <tbody>
            {rooms.data.items.map((r) => (
              <tr key={r.id}>
                <td>
                  <Link to={`/admin/rooms/${r.id}`}>{r.name}</Link>
                </td>
                <td>{r.floor ?? '—'}</td>
                <td>{r.deviceCount}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </>
  );
}

const deviceFields = [
  { name: 'name', label: 'Device name', required: true, maxLength: 200 },
  { name: 'manufacturer', label: 'Manufacturer', maxLength: 100 },
  { name: 'model', label: 'Model', maxLength: 100 },
  { name: 'serialNumber', label: 'Serial number', maxLength: 100 },
  { name: 'category', label: 'Category', maxLength: 100 },
  { name: 'notes', label: 'Notes', maxLength: 1000 },
];

export function RoomDetailPage() {
  const { id = '' } = useParams();
  const { can } = useAuth();
  const navigate = useNavigate();
  const [adding, setAdding] = useState(false);
  const [editingDevice, setEditingDevice] = useState<string | null>(null);
  const room = useLoad(() => api.get<Room>(`/api/rooms/${id}`), [id]);
  const devices = useLoad(() => api.get<Paged<Device>>(`/api/rooms/${id}/devices?pageSize=200`), [id]);
  const manage = can('HierarchyManage');

  if (room.error) return <ErrorMessage error={room.error} />;
  if (!room.data) return <Loading />;
  const r = room.data;

  return (
    <>
      <nav className="breadcrumb" aria-label="Breadcrumb">
        <Link to="/admin/customers">Customers</Link> › <Link to={`/admin/customers/${r.customerId}`}>Customer</Link> ›{' '}
        <Link to={`/admin/sites/${r.siteId}`}>Site</Link> › {r.name}
      </nav>
      <PageHeader title={r.name}>
        {manage && (
          <DeleteButton
            label={r.name}
            url={`/api/rooms/${r.id}`}
            onDeleted={() => navigate(`/admin/sites/${r.siteId}`)}
          />
        )}
      </PageHeader>
      <p className="muted">
        Manually created device records carry no live status. Live state appears only from verified monitoring
        connectors, as separate per-platform monitoring records.
      </p>
      <PageHeader title="Devices">
        {manage && !adding && <button onClick={() => setAdding(true)}>Add device</button>}
      </PageHeader>
      {adding && (
        <EntityForm
          fields={deviceFields}
          initial={{}}
          submitLabel="Create device"
          onCancel={() => setAdding(false)}
          onSubmit={async (v) => {
            await api.post(`/api/rooms/${r.id}/devices`, v);
            setAdding(false);
            devices.reload();
          }}
        />
      )}
      <ErrorMessage error={devices.error} />
      {devices.data && devices.data.items.length === 0 && <p className="muted">No devices yet.</p>}
      {devices.data && devices.data.items.length > 0 && (
        <table className="table">
          <thead>
            <tr>
              <th scope="col">Device</th>
              <th scope="col">Manufacturer / model</th>
              <th scope="col">Serial</th>
              <th scope="col">Origin</th>
              {manage && <th scope="col">Actions</th>}
            </tr>
          </thead>
          <tbody>
            {devices.data.items.map((d) =>
              editingDevice === d.id ? (
                <tr key={d.id}>
                  <td colSpan={5}>
                    <EntityForm
                      fields={deviceFields}
                      initial={{
                        name: d.name,
                        manufacturer: d.manufacturer ?? '',
                        model: d.model ?? '',
                        serialNumber: d.serialNumber ?? '',
                        category: d.category ?? '',
                        notes: d.notes ?? '',
                      }}
                      submitLabel="Save device"
                      onCancel={() => setEditingDevice(null)}
                      onSubmit={async (v) => {
                        await api.put(`/api/devices/${d.id}`, v);
                        setEditingDevice(null);
                        devices.reload();
                      }}
                    />
                  </td>
                </tr>
              ) : (
                <tr key={d.id}>
                  <td>{d.name}</td>
                  <td>{[d.manufacturer, d.model].filter(Boolean).join(' ') || '—'}</td>
                  <td>{d.serialNumber ?? '—'}</td>
                  <td>{d.origin}</td>
                  {manage && (
                    <td className="inline">
                      <button onClick={() => setEditingDevice(d.id)}>Edit</button>
                      <DeleteButton label={d.name} url={`/api/devices/${d.id}`} onDeleted={devices.reload} />
                    </td>
                  )}
                </tr>
              ),
            )}
          </tbody>
        </table>
      )}
    </>
  );
}
