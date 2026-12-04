import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { api } from '../api/client';
import { errorMessage } from '../api/messages';
import type { Employee } from '../api/types';

const emptyForm = { email: '', displayName: '', employeeNumber: '', initialPassword: '', isAdmin: false };

export function AdminEmployeesPage() {
  const [employees, setEmployees] = useState<Employee[]>([]);
  const [includeInactive, setIncludeInactive] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [form, setForm] = useState(emptyForm);
  const [editing, setEditing] = useState<{ id: string; displayName: string; employeeNumber: string } | null>(null);

  const reload = useCallback(async () => {
    setEmployees(await api.employees(includeInactive));
  }, [includeInactive]);

  useEffect(() => {
    let current = true;
    api.employees(includeInactive).then(
      (items) => current && setEmployees(items),
      (e: unknown) => current && setError(errorMessage(e)),
    );
    return () => {
      current = false;
    };
  }, [includeInactive]);

  async function run(action: () => Promise<unknown>) {
    setError(null);
    try {
      await action();
      await reload();
      return true;
    } catch (e) {
      setError(errorMessage(e));
      return false;
    }
  }

  async function create(event: FormEvent) {
    event.preventDefault();
    const ok = await run(() =>
      api.createEmployee({ ...form, employeeNumber: form.employeeNumber.trim() || null }),
    );
    if (ok) setForm(emptyForm);
  }

  async function saveEdit(event: FormEvent) {
    event.preventDefault();
    if (!editing) return;
    const ok = await run(() =>
      api.updateEmployee(editing.id, editing.displayName, editing.employeeNumber.trim() || null),
    );
    if (ok) setEditing(null);
  }

  return (
    <>
      {error && <p className="notice error" role="alert">{error}</p>}
      <section className="card">
        <div className="toolbar">
          <h2>Employees</h2>
          <label className="inline">
            <input type="checkbox" checked={includeInactive} onChange={(e) => setIncludeInactive(e.target.checked)} />
            Show inactive
          </label>
        </div>
        <table>
          <thead>
            <tr><th>Name</th><th>Email</th><th>Number</th><th>Status</th><th /></tr>
          </thead>
          <tbody>
            {employees.map((e) =>
              editing?.id === e.id ? (
                <tr key={e.id}>
                  <td colSpan={5}>
                    <form className="row" onSubmit={saveEdit}>
                      <input aria-label="Display name" value={editing.displayName} required
                        onChange={(ev) => setEditing({ ...editing, displayName: ev.target.value })} />
                      <input aria-label="Employee number" placeholder="Employee number" value={editing.employeeNumber}
                        onChange={(ev) => setEditing({ ...editing, employeeNumber: ev.target.value })} />
                      <button type="submit">Save</button>
                      <button type="button" onClick={() => setEditing(null)}>Cancel</button>
                    </form>
                  </td>
                </tr>
              ) : (
                <tr key={e.id} className={e.isActive ? undefined : 'inactive'}>
                  <td>{e.displayName}{e.isAdmin && <span className="badge">admin</span>}</td>
                  <td>{e.email}</td>
                  <td>{e.employeeNumber ?? '—'}</td>
                  <td>{!e.isActive ? 'Inactive' : e.isClockedIn ? 'Clocked in' : 'Clocked out'}</td>
                  <td className="actions">
                    <button type="button" onClick={() =>
                      setEditing({ id: e.id, displayName: e.displayName, employeeNumber: e.employeeNumber ?? '' })}>
                      Edit
                    </button>
                    {e.isActive ? (
                      <button type="button" onClick={() => void run(() => api.deactivateEmployee(e.id))}>Deactivate</button>
                    ) : (
                      <button type="button" onClick={() => void run(() => api.activateEmployee(e.id))}>Activate</button>
                    )}
                  </td>
                </tr>
              ),
            )}
          </tbody>
        </table>
      </section>

      <section className="card">
        <h2>Add employee</h2>
        <form className="grid" onSubmit={create}>
          <label>Email<input type="email" value={form.email} required
            onChange={(e) => setForm({ ...form, email: e.target.value })} /></label>
          <label>Display name<input value={form.displayName} required
            onChange={(e) => setForm({ ...form, displayName: e.target.value })} /></label>
          <label>Employee number (optional)<input value={form.employeeNumber}
            onChange={(e) => setForm({ ...form, employeeNumber: e.target.value })} /></label>
          <label>Initial password (min. 10 characters)<input type="password" autoComplete="new-password"
            value={form.initialPassword} required minLength={10}
            onChange={(e) => setForm({ ...form, initialPassword: e.target.value })} /></label>
          <label className="inline"><input type="checkbox" checked={form.isAdmin}
            onChange={(e) => setForm({ ...form, isAdmin: e.target.checked })} />Administrator</label>
          <button type="submit">Add employee</button>
        </form>
      </section>
    </>
  );
}
