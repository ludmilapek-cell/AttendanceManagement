import type { ReactNode } from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router';
import { AuthProvider, useAuth } from './auth/AuthContext';
import { Layout } from './components/Layout';
import { AdminEmployeesPage } from './pages/AdminEmployeesPage';
import { AdminShiftsPage } from './pages/AdminShiftsPage';
import { EmployeeHomePage } from './pages/EmployeeHomePage';
import { LoginPage } from './pages/LoginPage';

function RequireAuth({ children }: { children: ReactNode }) {
  const { me } = useAuth();
  if (me === undefined) return <p className="muted center">Loading…</p>;
  return me ? children : <Navigate to="/login" replace />;
}

function Home() {
  const { me, isAdmin } = useAuth();
  if (me?.employeeId) return <EmployeeHomePage />;
  return isAdmin ? <Navigate to="/admin/employees" replace /> : <p>No employee profile is linked to this account.</p>;
}

function AdminOnly({ children }: { children: ReactNode }) {
  const { isAdmin } = useAuth();
  return isAdmin ? children : <Navigate to="/" replace />;
}

export function App() {
  return (
    <AuthProvider>
      <BrowserRouter>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route element={<RequireAuth><Layout /></RequireAuth>}>
            <Route index element={<Home />} />
            <Route path="admin/employees" element={<AdminOnly><AdminEmployeesPage /></AdminOnly>} />
            <Route path="admin/shifts" element={<AdminOnly><AdminShiftsPage /></AdminOnly>} />
          </Route>
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </BrowserRouter>
    </AuthProvider>
  );
}
