/**
 * CSRF Protection and Antiforgery Token Utilities for BookFlow.
 * Complies with ADR-0003 and Ticket T-13.
 */

export const CSRF_COOKIE_NAME = 'XSRF-TOKEN';
export const CSRF_HEADER_NAME = 'X-XSRF-TOKEN';
export const CSRF_BOOTSTRAP_ENDPOINT = '/api/v1/auth/csrf';

/**
 * Extracts the JavaScript-readable XSRF-TOKEN cookie from document.cookie.
 * Returns null if running server-side or if the cookie is not present.
 */
export function getXsrfTokenFromCookie(): string | null {
  if (typeof document === 'undefined' || !document.cookie) {
    return null;
  }

  const cookies = document.cookie.split(';');
  for (const cookie of cookies) {
    const trimmed = cookie.trim();
    if (trimmed.startsWith(`${CSRF_COOKIE_NAME}=`)) {
      const value = trimmed.slice(CSRF_COOKIE_NAME.length + 1);
      try {
        return decodeURIComponent(value);
      } catch {
        return value;
      }
    }
  }

  return null;
}

/**
 * Checks whether a valid CSRF request token is currently available in document.cookie.
 */
export function isCsrfBootstrapped(): boolean {
  return Boolean(getXsrfTokenFromCookie());
}

export interface BootstrapCsrfOptions {
  customFetch?: typeof fetch;
  endpoint?: string;
}

/**
 * Invokes the anonymous bootstrap endpoint to issue the framework-managed HttpOnly cookie
 * and the JavaScript-readable XSRF-TOKEN cookie.
 * Adheres to credentials: 'same-origin' to respect the Next.js BFF proxy boundary.
 */
export async function bootstrapCsrf(options: BootstrapCsrfOptions = {}): Promise<boolean> {
  const fetchFn = options.customFetch || globalThis.fetch;
  const endpoint = options.endpoint || CSRF_BOOTSTRAP_ENDPOINT;

  try {
    const response = await fetchFn(endpoint, {
      method: 'GET',
      credentials: 'same-origin',
      headers: {
        Accept: 'application/json',
      },
    });

    return response.ok;
  } catch {
    // Fail safely without throwing or leaking internal details
    return false;
  }
}

/**
 * Ensures an XSRF token is present in cookies, invoking bootstrapCsrf if missing.
 * Returns the token string or null if unavailable.
 */
export async function ensureCsrfToken(options: BootstrapCsrfOptions = {}): Promise<string | null> {
  let token = getXsrfTokenFromCookie();
  if (!token && typeof window !== 'undefined') {
    await bootstrapCsrf(options);
    token = getXsrfTokenFromCookie();
  }
  return token;
}

