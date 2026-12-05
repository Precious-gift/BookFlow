import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query';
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

/**
 * Ends the current server-backed session. The API client attaches the established
 * CSRF header and same-origin credentials for this unsafe request.
 */
export function logoutCurrentSession() {
  return apiClient<void>('/api/v1/auth/logout', { method: 'POST' });
}

export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
}

export function changeCurrentPassword(request: ChangePasswordRequest) {
  return apiClient<void>('/api/v1/auth/change-password', {
    method: 'POST',
    body: request,
  });
}

/**
 * Removes all authenticated and tenant-scoped data from the shared browser cache.
 * Cancelling first prevents active authenticated queries from winning a race and
 * repopulating the cache after logout.
 */
export async function clearAuthenticatedClientState(queryClient: QueryClient) {
  await queryClient.cancelQueries();
  queryClient.clear();
}

export function useLogout() {
  const queryClient = useQueryClient();

  return useMutation<void, ApiClientError>({
    mutationFn: logoutCurrentSession,
    onSuccess: async () => {
      await clearAuthenticatedClientState(queryClient);
    },
    onError: async (error) => {
      // A 401 means the server has already rejected this session. Clear local
      // authenticated state before the caller redirects so stale tenant data
      // cannot survive into a subsequent login.
      if (error.status === 401) {
        await clearAuthenticatedClientState(queryClient);
      }
    },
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
