/**
 * Centralized API Client for BookFlow.
 * Enforces same-origin credentials for session cookie forwarding across the Next.js BFF proxy.
 * Adheres to ADR-0002, ADR-0003, and Ticket T-12.
 */

import { CSRF_HEADER_NAME, getXsrfTokenFromCookie } from './csrf';

export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  errors?: Record<string, string[]>;
  [key: string]: unknown;
}

export class ApiClientError extends Error {
  readonly status: number;
  readonly problemDetails?: ProblemDetails;
  readonly response: Response;

  constructor(message: string, response: Response, problemDetails?: ProblemDetails) {
    super(message);
    this.name = 'ApiClientError';
    this.status = response.status;
    this.response = response;
    this.problemDetails = problemDetails;
  }
}

export interface RequestOptions extends Omit<RequestInit, 'body'> {
  /** Optional decoder for JSON contracts containing exact decimal values. */
  parseJson?: (text: string) => unknown;
  body?: unknown;
  params?: Record<string, string | number | boolean | undefined | null>;
  skipCsrf?: boolean;
}

/**
 * Builds a URL with query parameters appended safely.
 */
function buildUrl(path: string, params?: Record<string, string | number | boolean | undefined | null>): string {
  if (!params) return path;

  const searchParams = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null) {
      searchParams.append(key, String(value));
    }
  }

  const queryString = searchParams.toString();
  if (!queryString) return path;

  const separator = path.includes('?') ? '&' : '?';
  return `${path}${separator}${queryString}`;
}

const UNSAFE_HTTP_METHODS = new Set(['POST', 'PUT', 'DELETE', 'PATCH']);

/**
 * Shared fetch client configured with credentials: 'same-origin' and CSRF header attachment.
 */
export async function apiClient<T = unknown>(
  path: string,
  options: RequestOptions = {}
): Promise<T> {
  return (await apiClientWithHeaders<T>(path, options)).data;
}

export async function apiClientWithHeaders<T>(
  path: string,
  options: RequestOptions = {}
): Promise<{ data: T; headers: Headers }> {
  const { body, headers = {}, params, skipCsrf, parseJson, ...customConfig } = options;

  const url = buildUrl(path, params);

  const requestHeaders = new Headers(headers as HeadersInit);
  if (!requestHeaders.has('Accept')) {
    requestHeaders.set('Accept', 'application/json');
  }

  const method = (options.method || (body ? 'POST' : 'GET')).toUpperCase();

  // Attach CSRF token on mutating requests according to ADR-0003 and Ticket T-13
  if (UNSAFE_HTTP_METHODS.has(method) && !skipCsrf) {
    if (!requestHeaders.has(CSRF_HEADER_NAME)) {
      const token = getXsrfTokenFromCookie();
      if (token) {
        requestHeaders.set(CSRF_HEADER_NAME, token);
      }
    }
  }

  let requestBody: BodyInit | undefined = undefined;
  if (body !== undefined && body !== null) {
    if (body instanceof FormData || body instanceof URLSearchParams || typeof body === 'string') {
      requestBody = body as BodyInit;
    } else {
      if (!requestHeaders.has('Content-Type')) {
        requestHeaders.set('Content-Type', 'application/json');
      }
      requestBody = JSON.stringify(body);
    }
  }

  const config: RequestInit = {
    method,
    credentials: 'same-origin', // Required by ADR-0002 / T-12 for BFF session cookie forwarding
    headers: requestHeaders,
    body: requestBody,
    ...customConfig,
  };

  const response = await fetch(url, config);

  if (!response.ok) {
    let problemDetails: ProblemDetails | undefined = undefined;
    const contentType = response.headers.get('content-type');
    if (contentType && (contentType.includes('application/json') || contentType.includes('application/problem+json'))) {
      try {
        problemDetails = await response.json();
      } catch {
        // Fallback to text if JSON parsing fails
      }
    }

    const errorMessage =
      problemDetails?.detail ||
      problemDetails?.title ||
      `HTTP request failed with status ${response.status} (${response.statusText})`;

    throw new ApiClientError(errorMessage, response, problemDetails);
  }

  // Handle 204 No Content
  if (response.status === 204) {
    return { data: undefined as T, headers: response.headers };
  }

  const contentType = response.headers.get('content-type');
  if (contentType && contentType.includes('application/json')) {
    const data = parseJson ? parseJson(await response.text()) : await response.json();
    return { data: data as T, headers: response.headers };
  }

  return { data: await response.text() as T, headers: response.headers };
}

export const api = {
  get: <T>(url: string, options?: Omit<RequestOptions, 'method' | 'body'>) =>
    apiClient<T>(url, { ...options, method: 'GET' }),

  post: <T>(url: string, body?: unknown, options?: Omit<RequestOptions, 'method' | 'body'>) =>
    apiClient<T>(url, { ...options, method: 'POST', body }),

  put: <T>(url: string, body?: unknown, options?: Omit<RequestOptions, 'method' | 'body'>) =>
    apiClient<T>(url, { ...options, method: 'PUT', body }),

  patch: <T>(url: string, body?: unknown, options?: Omit<RequestOptions, 'method' | 'body'>) =>
    apiClient<T>(url, { ...options, method: 'PATCH', body }),

  delete: <T>(url: string, options?: Omit<RequestOptions, 'method' | 'body'>) =>
    apiClient<T>(url, { ...options, method: 'DELETE' }),
};

export default apiClient;
