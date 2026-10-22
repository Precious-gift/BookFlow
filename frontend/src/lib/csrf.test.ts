import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import {
  CSRF_COOKIE_NAME,
  CSRF_HEADER_NAME,
  CSRF_BOOTSTRAP_ENDPOINT,
  getXsrfTokenFromCookie,
  isCsrfBootstrapped,
  bootstrapCsrf,
  ensureCsrfToken,
} from './csrf';

describe('csrf utilities', () => {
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
    vi.restoreAllMocks();
  });

  it('exports correct constants per ADR-0003 and Ticket T-13', () => {
    expect(CSRF_COOKIE_NAME).toBe('XSRF-TOKEN');
    expect(CSRF_HEADER_NAME).toBe('X-XSRF-TOKEN');
    expect(CSRF_BOOTSTRAP_ENDPOINT).toBe('/api/v1/auth/csrf');
  });

  describe('getXsrfTokenFromCookie', () => {
    it('returns null when document.cookie is empty', () => {
      cookieStore = '';
      expect(getXsrfTokenFromCookie()).toBeNull();
    });

    it('returns null when XSRF-TOKEN cookie is not present', () => {
      cookieStore = 'other_cookie=123; session=abc';
      expect(getXsrfTokenFromCookie()).toBeNull();
    });

    it('extracts and decodes XSRF-TOKEN cookie value correctly', () => {
      cookieStore = 'theme=dark; XSRF-TOKEN=test%20csrf%2Btoken%3D; visitor_id=456';
      expect(getXsrfTokenFromCookie()).toBe('test csrf+token=');
    });

    it('returns raw value if URI decoding fails', () => {
      cookieStore = 'XSRF-TOKEN=%E0%A4%A';
      expect(getXsrfTokenFromCookie()).toBe('%E0%A4%A');
    });
  });

  describe('isCsrfBootstrapped', () => {
    it('returns false when token cookie is absent', () => {
      cookieStore = 'foo=bar';
      expect(isCsrfBootstrapped()).toBe(false);
    });

    it('returns true when token cookie is present', () => {
      cookieStore = 'XSRF-TOKEN=active-token';
      expect(isCsrfBootstrapped()).toBe(true);
    });
  });

  describe('bootstrapCsrf', () => {
    it('calls GET /api/v1/auth/csrf with credentials: same-origin', async () => {
      const mockFetch = vi.fn().mockResolvedValue({
        ok: true,
        status: 200,
        headers: new Headers({ 'content-type': 'application/json' }),
        json: async () => ({ success: true }),
      });

      const success = await bootstrapCsrf({ customFetch: mockFetch as unknown as typeof fetch });

      expect(mockFetch).toHaveBeenCalledTimes(1);
      const [endpoint, init] = mockFetch.mock.calls[0];
      expect(endpoint).toBe('/api/v1/auth/csrf');
      expect(init.method).toBe('GET');
      expect(init.credentials).toBe('same-origin');
      expect(init.headers.Accept).toBe('application/json');
      expect(success).toBe(true);
    });

    it('returns false and fails safely on non-ok HTTP response', async () => {
      const mockFetch = vi.fn().mockResolvedValue({
        ok: false,
        status: 500,
      });

      const success = await bootstrapCsrf({ customFetch: mockFetch as unknown as typeof fetch });
      expect(success).toBe(false);
    });

    it('returns false and fails safely on network rejection without throwing', async () => {
      const mockFetch = vi.fn().mockRejectedValue(new Error('Network error'));

      const success = await bootstrapCsrf({ customFetch: mockFetch as unknown as typeof fetch });
      expect(success).toBe(false);
    });
  });

  describe('ensureCsrfToken', () => {
    it('returns existing token without bootstrapping if already present', async () => {
      cookieStore = 'XSRF-TOKEN=existing-token-abc';
      const mockFetch = vi.fn();

      const token = await ensureCsrfToken({ customFetch: mockFetch as unknown as typeof fetch });

      expect(token).toBe('existing-token-abc');
      expect(mockFetch).not.toHaveBeenCalled();
    });

    it('bootstraps when cookie is missing and returns newly available token', async () => {
      cookieStore = '';
      const mockFetch = vi.fn().mockImplementation(async () => {
        cookieStore = 'XSRF-TOKEN=freshly-bootstrapped';
        return {
          ok: true,
          status: 200,
          headers: new Headers({ 'content-type': 'application/json' }),
          json: async () => ({ success: true }),
        };
      });

      const token = await ensureCsrfToken({ customFetch: mockFetch as unknown as typeof fetch });

      expect(mockFetch).toHaveBeenCalledTimes(1);
      expect(token).toBe('freshly-bootstrapped');
    });
  });
});
