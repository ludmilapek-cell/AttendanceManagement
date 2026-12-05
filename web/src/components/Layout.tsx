import { NavLink, Outlet } from 'react-router';
import { useAuth } from '../auth/AuthContext';
import { TimeAttribution } from './TimeAttribution';

export function Layout() {
  const { me, isAdmin, logout } = useAuth();
  return (
    <>
      <header>
        <span className="brand">Time Clock · {me?.tenant.name}</span>
        <nav>
          {me?.employeeId && <NavLink to="/" end>My time</NavLink>}
          {isAdmin && <NavLink to="/admin/employees">Employees</NavLink>}
          {isAdmin && <NavLink to="/admin/shifts">Shifts</NavLink>}
        </nav>
        <span className="user">
          {me?.displayName}
          <button type="button" className="link" onClick={() => void logout()}>Sign out</button>
        </span>
      </header>
      <main>
        <Outlet />
      </main>
      <TimeAttribution />
    </>
  );
}
