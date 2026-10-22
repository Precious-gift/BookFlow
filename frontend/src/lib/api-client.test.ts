import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { apiClient, api, ApiClientError } from './api-client';

describe('apiClient', () => {
  const originalFetch = globalThis.fetch;
  let cookieStore = '';

  beforeEach(() => {
    vi.restoreAllMocks();
    cookieStore = '';
    vi.spyOn(document, 'cookie', 'get').mockImplementation(() => cookieStore);
    vi.spyOn(document, 'cookie', 'set').mockImplementation((val: string) => {
      cookieStore = val;
    });
  });

  afterEach(() => {
    globalThis.fetch = originalFetch;
    vi.restoreAllMocks();
  });

  it('enforces credentials: "same-origin" on GET requests', async () => {
    const mockFetch = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      headers: new Headers({ 'content-type': 'application/json' }),
      json: async () => ({ success: true }),
    });
    globalThis.fetch = mockFetch;

    const data = await apiClient('/api/v1/auth/me');

    expect(mockFetch).toHaveBeenCalledTimes(1);
    const [url, config] = mockFetch.mock.calls[0];
    expect(url).toBe('/api/v1/auth/me');
    expect(config.credentials).toBe('same-origin');
    expect(config.method).toBe('GET');
    expect(data).toEqual({ success: true });
  });

  it('enforces credentials: "same-origin" on POST requests with JSON payload', async () => {
    const mockFetch = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      headers: new Headers({ 'content-type': 'application/json' }),
      json: async () => ({ token: 'mock' }),
    });
    globalThis.fetch = mockFetch;

    const payload = { email: 'owner@example.com', password: 'Password123!' };
    await api.post('/api/v1/auth/login', payload);

    expect(mockFetch).toHaveBeenCalledTimes(1);
    const [url, config] = mockFetch.mock.calls[0];
    expect(url).toBe('/api/v1/auth/login');
    expect(config.credentials).toBe('same-origin');
    expect(config.method).toBe('POST');
    expect(config.body).toBe(JSON.stringify(payload));
    expect(config.headers.get('Content-Type')).toBe('application/json');
    expect(config.headers.get('Accept')).toBe('application/json');
  });

  it('appends query parameters cleanly', async () => {
    const mockFetch = vi.fn().mockResolvedValue({
      ok: true,
      status: 200,
      headers: new Headers({ 'content-type': 'application/json' }),
      json: async () => ([]),
    });
    globalThis.fetch = mockFetch;

    await api.get('/api/v1/appointments', {
      params: { startDate: '2026-10-21', status: 'Pending', count: 10 },
    });

    const [url] = mockFetch.mock.calls[0];
    expect(url).toBe('/api/v1/appointments?startDate=2026-10-21&status=Pending&count=10');
  });

  it('throws ApiClientError with RFC 7807 Problem Details on non-2xx status', async () => {
    const problemDetails = {
      type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
      title: 'One or more validation errors occurred.',
      status: 400,
      detail: 'Validation failed for request.',
      errors: {
        email: ['Invalid email format.'],
      },
    };

    const mockFetch = vi.fn().mockResolvedValue({
      ok: false,
      status: 400,
      statusText: 'Bad Request',
      headers: new Headers({ 'content-type': 'application/problem+json' }),
      json: async () => problemDetails,
    });
    globalThis.fetch = mockFetch;

    await expect(api.post('/api/v1/auth/register', {})).rejects.toThrowError(ApiClientError);

    try {
      await api.post('/api/v1/auth/register', {});
    } catch (err: unknown) {
      const error = err as ApiClientError;
      expect(error.status).toBe(400);
      expect(error.problemDetails).toEqual(problemDetails);
      expect(error.message).toBe('Validation failed for request.');
    }
  });

  it('returns undefined on 204 No Content', async () => {
    const mockFetch = vi.fn().mockResolvedValue({
      ok: true,
      status: 204,
      statusText: 'No Content',
      headers: new Headers(),
    });
    globalThis.fetch = mockFetch;

    const result = await api.delete('/api/v1/items/123');
    expect(result).toBeUndefined();
  });

  describe('CSRF protection interceptor (T-13 / ADR-0003)', () => {
    it('automatically attaches X-XSRF-TOKEN header to unsafe requests when cookie exists', async () => {
      document.cookie = 'XSRF-TOKEN=test-csrf-token-123';
      const mockFetch = vi.fn().mockResolvedValue({
        ok: true,
        status: 200,
        headers: new Headers({ 'content-type': 'application/json' }),
        json: async () => ({ success: true }),
      });
      globalThis.fetch = mockFetch;

      await api.post('/api/v1/appointments', { title: 'Consultation' });

      expect(mockFetch).toHaveBeenCalledTimes(1);
      const [, config] = mockFetch.mock.calls[0];
      expect(config.headers.get('X-XSRF-TOKEN')).toBe('test-csrf-token-123');
    });

    it('attaches X-XSRF-TOKEN to PUT, PATCH, and DELETE requests', async () => {
      document.cookie = 'XSRF-TOKEN=mutating-token';
      const mockFetch = vi.fn().mockResolvedValue({
        ok: true,
        status: 204,
        headers: new Headers(),
      });
      globalThis.fetch = mockFetch;

      await api.put('/api/v1/appointments/1', { title: 'Update' });
      expect(mockFetch.mock.calls[0][1].headers.get('X-XSRF-TOKEN')).toBe('mutating-token');

      await api.patch('/api/v1/appointments/1', { title: 'Patch' });
      expect(mockFetch.mock.calls[1][1].headers.get('X-XSRF-TOKEN')).toBe('mutating-token');

      await api.delete('/api/v1/appointments/1');
      expect(mockFetch.mock.calls[2][1].headers.get('X-XSRF-TOKEN')).toBe('mutating-token');
    });

    it('does NOT attach X-XSRF-TOKEN header to safe GET requests', async () => {
      document.cookie = 'XSRF-TOKEN=test-csrf-token-123';
      const mockFetch = vi.fn().mockResolvedValue({
        ok: true,
        status: 200,
        headers: new Headers({ 'content-type': 'application/json' }),
        json: async () => ({}),
      });
      globalThis.fetch = mockFetch;

      await api.get('/api/v1/appointments');

      expect(mockFetch).toHaveBeenCalledTimes(1);
      const [, config] = mockFetch.mock.calls[0];
      expect(config.headers.has('X-XSRF-TOKEN')).toBe(false);
    });

    it('preserves caller-specified X-XSRF-TOKEN header', async () => {
      document.cookie = 'XSRF-TOKEN=default-cookie-token';
      const mockFetch = vi.fn().mockResolvedValue({
        ok: true,
        status: 200,
        headers: new Headers({ 'content-type': 'application/json' }),
        json: async () => ({}),
      });
      globalThis.fetch = mockFetch;

      await api.post('/api/v1/appointments', {}, {
        headers: { 'X-XSRF-TOKEN': 'custom-override-token' },
      });

      expect(mockFetch).toHaveBeenCalledTimes(1);
      const [, config] = mockFetch.mock.calls[0];
      expect(config.headers.get('X-XSRF-TOKEN')).toBe('custom-override-token');
    });

    it('skips CSRF header attachment when skipCsrf: true is provided', async () => {
      document.cookie = 'XSRF-TOKEN=test-token';
      const mockFetch = vi.fn().mockResolvedValue({
        ok: true,
        status: 200,
        headers: new Headers({ 'content-type': 'application/json' }),
        json: async () => ({}),
      });
      globalThis.fetch = mockFetch;

      await api.post('/api/v1/auth/register', {}, { skipCsrf: true });

      expect(mockFetch).toHaveBeenCalledTimes(1);
      const [, config] = mockFetch.mock.calls[0];
      expect(config.headers.has('X-XSRF-TOKEN')).toBe(false);
    });

    it('does NOT attach X-XSRF-TOKEN header when token cookie is absent', async () => {
      cookieStore = '';
      const mockFetch = vi.fn().mockResolvedValue({
        ok: true,
        status: 200,
        headers: new Headers({ 'content-type': 'application/json' }),
        json: async () => ({ created: true }),
      });
      globalThis.fetch = mockFetch;

      await api.post('/api/v1/items', { name: 'Item' });

      expect(mockFetch).toHaveBeenCalledTimes(1);
      const [, config] = mockFetch.mock.calls[0];
      expect(config.headers.has('X-XSRF-TOKEN')).toBe(false);
    });
  });
});
