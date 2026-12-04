import type { AdminShift, AttendanceStatus, Employee, Me, NewEmployee, Problem, Shift } from './types';

/** The server answered with an error status. `problem.code` is the stable machine-readable reason. */
export class ApiError extends Error {
  readonly status: number;
  readonly problem: Problem;
  readonly retryAfterSeconds: number | undefined;

  constructor(status: number, problem: Problem, retryAfterSeconds?: number) {
    super(problem.detail ?? problem.title ?? `Request failed with status ${status}`);
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
    this.retryAfterSeconds = retryAfterSeconds;
  }

  get code(): string | undefined {
    return this.problem.code;
  }
}

/** No response at all (offline, server down, connection reset). The outcome of the request is unknown. */
export class NetworkError extends Error {
  constructor(cause: unknown) {
    super('The server could not be reached.', { cause });
    this.name = 'NetworkError';
  }
}

let unauthorizedHandler: (() => void) | null = null;

/** Called when a request (other than login or the session probe) gets 401, e.g. after the session expired. */
export function setUnauthorizedHandler(handler: (() => void) | null): void {
  unauthorizedHandler = handler;
}

/**
 * The only way the SPA talks to the API. Every request sends the CSRF header the API requires.
 * Requests are never retried automatically: a punch must not be repeated without the user deciding to.
 */
export async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  const headers: Record<string, string> = {
    Accept: 'application/json',
    'X-Requested-With': 'XMLHttpRequest',
  };
  if (body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }

  let response: Response;
  try {
    response = await fetch(path, {
      method,
      headers,
      credentials: 'same-origin',
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch (error) {
    throw new NetworkError(error);
  }

  if (response.ok) {
    return (response.status === 204 ? undefined : await response.json()) as T;
  }

  let problem: Problem;
  try {
    problem = (await response.json()) as Problem;
  } catch {
    problem = { status: response.status, title: response.statusText };
  }

  const retryAfter = Number(response.headers.get('Retry-After'));
  if (response.status === 401 && path !== '/api/auth/login' && path !== '/api/me') {
    unauthorizedHandler?.();
  }

  throw new ApiError(response.status, problem, Number.isFinite(retryAfter) && retryAfter > 0 ? retryAfter : undefined);
}

const query = (params: Record<string, string | undefined>) =>
  new URLSearchParams(Object.entries(params).filter((e): e is [string, string] => !!e[1])).toString();

export const api = {
  me: () => request<Me>('GET', '/api/me'),
  login: (email: string, password: string) => request<void>('POST', '/api/auth/login', { email, password }),
  logout: () => request<void>('POST', '/api/auth/logout'),

  status: () => request<AttendanceStatus>('GET', '/api/attendance/status'),
  /** No body: the server takes the time from the external Zurich time API, never from the browser. */
  clockIn: () => request<Shift>('POST', '/api/attendance/clock-in'),
  clockOut: () => request<Shift>('POST', '/api/attendance/clock-out'),
  myShifts: (from: string, to: string) =>
    request<{ items: Shift[] }>('GET', `/api/attendance/shifts?${query({ from, to })}`).then((r) => r.items),

  employees: (includeInactive: boolean) =>
    request<{ items: Employee[] }>('GET', `/api/admin/employees?includeInactive=${includeInactive}`).then((r) => r.items),
  createEmployee: (employee: NewEmployee) => request<Employee>('POST', '/api/admin/employees', employee),
  updateEmployee: (id: string, displayName: string, employeeNumber: string | null) =>
    request<Employee>('PUT', `/api/admin/employees/${id}`, { displayName, employeeNumber }),
  deactivateEmployee: (id: string) => request<void>('POST', `/api/admin/employees/${id}/deactivate`),
  activateEmployee: (id: string) => request<void>('POST', `/api/admin/employees/${id}/activate`),
  adminShifts: (from: string, to: string, employeeId?: string) =>
    request<{ items: AdminShift[] }>('GET', `/api/admin/shifts?${query({ from, to, employeeId })}`).then((r) => r.items),
};
