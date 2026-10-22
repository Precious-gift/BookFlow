'use client';

import {
  isServer,
  QueryClient,
  QueryClientProvider as TanStackQueryClientProvider,
} from '@tanstack/react-query';
import { useEffect, type ReactNode } from 'react';

import { apiClient } from '@/lib/api-client';
import { bootstrapCsrf } from '@/lib/csrf';

/**
 * Creates a configured QueryClient instance.
 */
function makeQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 60 * 1000,
        refetchOnWindowFocus: false,
        retry: 1,
        queryFn: async ({ queryKey }) => {
          const path = Array.isArray(queryKey) ? String(queryKey[0]) : String(queryKey);
          return apiClient(path);
        },
      },
    },
  });
}

let browserQueryClient: QueryClient | undefined = undefined;

/**
 * Returns a QueryClient instance:
 * - On the server: always creates a new instance to avoid cross-request data leaks.
 * - On the browser: reuses a singleton instance so React does not discard cache
 *   if it suspends during initial render.
 */
export function getQueryClient(): QueryClient {
  if (isServer) {
    return makeQueryClient();
  }
  if (!browserQueryClient) {
    browserQueryClient = makeQueryClient();
  }
  return browserQueryClient;
}

/**
 * Global TanStack Query Client Provider for BookFlow.
 * Enforces proper client boundary, bootstraps CSRF antiforgery tokens,
 * and maintains safe lifecycle across Suspense renders.
 */
export function QueryProvider({ children }: { children: ReactNode }) {
  const queryClient = getQueryClient();

  useEffect(() => {
    // Proactively bootstrap CSRF request token on client mount (T-13 / ADR-0003)
    bootstrapCsrf().catch(() => {});
  }, []);

  return (
    <TanStackQueryClientProvider client={queryClient}>
      {children}
    </TanStackQueryClientProvider>
  );
}

export default QueryProvider;
