/** Shapes returned by the API (camelCase JSON). Times are ISO-8601 with the provider's Zurich offset. */

export interface Shift {
  id: string;
  clockInAt: string;
  clockInSource: string;
  clockOutAt: string | null;
  clockOutSource: string | null;
  durationSeconds: number | null;
  isOpen: boolean;
  /** Display-only: open longer than the configured limit. Computed by the server. */
  isOverdue: boolean;
  /** Display-only: closed but longer than that limit (probably a forgotten clock-out). Check before payroll. */
  needsReview: boolean;
}

export interface AdminShift extends Shift {
  employeeId: string;
  employeeName: string;
}

export interface AttendanceStatus {
  state: 'clockedIn' | 'clockedOut';
  openShift: Shift | null;
}

export interface Me {
  userId: string;
  email: string | null;
  displayName: string | null;
  roles: string[];
  employeeId: string | null;
  tenant: { id: string; name: string; timeZoneId: string };
}

export interface Employee {
  id: string;
  displayName: string;
  email: string | null;
  employeeNumber: string | null;
  isActive: boolean;
  isAdmin: boolean;
  isClockedIn: boolean;
}

export interface NewEmployee {
  email: string;
  displayName: string;
  employeeNumber: string | null;
  initialPassword: string;
  isAdmin: boolean;
}

/** RFC 9457 ProblemDetails with the API's extensions. */
export interface Problem {
  status: number;
  title?: string;
  detail?: string;
  code?: string;
  errors?: Record<string, string[]>;
  openShift?: Shift | null;
  lastShift?: Shift | null;
  traceId?: string;
}
