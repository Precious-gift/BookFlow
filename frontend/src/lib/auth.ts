import { useQuery, type QueryClient } from '@tanstack/react-query';
import { apiClient, type ApiClientError } from '@/lib/api-client';

export interface AuthenticatedUser {
  id: string;
  email: string;
  role: string;
  businessId: string | null;
}

export const currentUserQueryKey = ['/api/v1/auth/me'] as const;

export function fetchCurrentUser() {
  return apiClient<AuthenticatedUser>('/api/v1/auth/me');
}

export function useCurrentUser() {
  return useQuery<AuthenticatedUser, ApiClientError>({
    queryKey: currentUserQueryKey,
    queryFn: fetchCurrentUser,
    retry: false,
    staleTime: 60_000,
  });
}

export function fetchCurrentUserWithQueryClient(queryClient: QueryClient) {
  return queryClient.fetchQuery({
    queryKey: currentUserQueryKey,
    queryFn: fetchCurrentUser,
    retry: false,
    staleTime: 60_000,
  });
}

export function roleDestination(role: string): '/portal' | '/admin' | null {
  if (role === 'Owner') return '/portal';
  if (role === 'Admin') return '/admin';
  return null;
}

/** Identifies a failed post-login /me lookup without treating it as bad credentials. */
export class CurrentUserLookupError extends Error {
  readonly cause: unknown;

  constructor(cause: unknown) {
    super('Unable to verify the authenticated user.');
    this.name = 'CurrentUserLookupError';
    this.cause = cause;
  }
}
