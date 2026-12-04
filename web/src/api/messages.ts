import { ApiError, NetworkError } from './client';

const byCode: Record<string, string> = {
  invalid_credentials: 'Email or password is incorrect, or the account is locked or inactive.',
  time_source_unavailable: 'NOT recorded: the official Zurich time service is unavailable. Please try again in a moment.',
  time_source_invalid: 'NOT recorded: the official Zurich time service returned an invalid time. Please try again in a moment.',
  time_source_inconsistent: 'NOT recorded: the official time was earlier than your clock-in. Please try again in a moment.',
  already_clocked_in: 'You are already clocked in.',
  not_clocked_in: 'You are not clocked in.',
  employee_inactive: 'Your employee account is inactive. Please contact your administrator.',
  rate_limited: 'Too many requests. Please wait a moment and try again.',
  email_taken: 'This email address is already in use.',
  employee_number_taken: 'This employee number is already used by another employee.',
  employee_has_open_shift: 'This employee is clocked in. They must clock out before they can be deactivated.',
  cannot_deactivate_self: 'You cannot deactivate your own account.',
  range_too_large: 'The date range is too large (at most 62 days).',
  not_found: 'Not found.',
  forbidden: 'You are not allowed to do this.',
  unauthenticated: 'Please sign in.',
};

/** A user-facing message for any error thrown by the API client. */
export function errorMessage(error: unknown): string {
  if (error instanceof NetworkError) {
    return 'The server could not be reached. Check your connection and try again.';
  }

  if (error instanceof ApiError) {
    if (error.code === 'validation_failed' && error.problem.errors) {
      return Object.values(error.problem.errors).flat().join(' ');
    }

    const message = (error.code && byCode[error.code]) ?? error.problem.detail ?? error.problem.title;
    const retry = error.status === 503 && error.retryAfterSeconds ? ` (retry in about ${error.retryAfterSeconds} s)` : '';
    return (message ?? 'Something went wrong.') + retry;
  }

  return 'Something went wrong.';
}
