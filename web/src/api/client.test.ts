import { json, mockFetch } from '../test/http';
import { ApiError, NetworkError, api, setUnauthorizedHandler } from './client';
import { errorMessage } from './messages';

afterEach(() => {
  vi.unstubAllGlobals();
  setUnauthorizedHandler(null);
});

describe('api client', () => {
  it('sends the CSRF header and no body for a punch', async () => {
    const fetchMock = mockFetch(json(201, { id: '1' }));

    await api.clockIn();

    const [path, init] = fetchMock.mock.calls[0]!;
    expect(path).toBe('/api/attendance/clock-in');
    expect(init?.method).toBe('POST');
    expect(init?.body).toBeUndefined();
    expect((init?.headers as Record<string, string>)['X-Requested-With']).toBe('XMLHttpRequest');
  });

  it('turns ProblemDetails into an ApiError with code and Retry-After', async () => {
    mockFetch(json(503, { status: 503, code: 'time_source_unavailable', detail: 'NOT recorded' }, { 'Retry-After': '15' }));

    const error = await api.clockIn().catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).code).toBe('time_source_unavailable');
    expect((error as ApiError).retryAfterSeconds).toBe(15);
    expect(errorMessage(error)).toBe(
      'NOT recorded: the official Zurich time service is unavailable. Please try again in a moment. (retry in about 15 s)',
    );
  });

  it('reports a failed connection as a NetworkError', async () => {
    mockFetch(new TypeError('Failed to fetch'));

    await expect(api.status()).rejects.toBeInstanceOf(NetworkError);
  });

  it('signals an expired session, except for the login and session probe', async () => {
    const onUnauthorized = vi.fn();
    setUnauthorizedHandler(onUnauthorized);
    mockFetch(json(401, { code: 'unauthenticated' }), json(401, { code: 'invalid_credentials' }));

    await api.status().catch(() => undefined);
    await api.login('a@b.test', 'x').catch(() => undefined);

    expect(onUnauthorized).toHaveBeenCalledTimes(1);
  });

  it('joins validation errors into one message', () => {
    const error = new ApiError(400, { status: 400, code: 'validation_failed', errors: { email: ['Email is required.'] } });
    expect(errorMessage(error)).toBe('Email is required.');
  });
});
