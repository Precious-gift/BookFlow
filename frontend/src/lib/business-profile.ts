import { useMutation, useQuery, type QueryClient } from '@tanstack/react-query';
import { apiClient, type ApiClientError, type ProblemDetails } from '@/lib/api-client';
import { z } from 'zod';

export interface BusinessProfile {
  name: string;
  slug: string;
  timeZoneId: string;
  currencyCode: string;
  currencySymbol: string;
  bio: string | null;
  logoUrl: string | null;
  category: string | null;
  address: string | null;
  phone: string | null;
  email: string | null;
}

export type UpdateBusinessProfileRequest = {
  name: string;
  slug: string;
  timeZoneId: string;
  currencyCode: string;
  currencySymbol: string;
  bio: string;
  logoUrl: string;
  category: string;
  address: string;
  phone: string;
  email: string;
};

export const businessProfileQueryKey = ['/api/v1/business-profile'] as const;

const slugPattern = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;
const phonePattern = /^\+?[0-9][0-9\s().-]*[0-9]$/;
const emailPattern = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;

function isValidIanaTimeZone(value: string) {
  if (!value.trim()) return false;

  try {
    new Intl.DateTimeFormat('en-US', { timeZone: value }).format();
    return true;
  } catch {
    return false;
  }
}

export const businessProfileSchema = z
  .object({
    name: z.string().trim().min(1, 'Name is required.').max(100, 'Name must not exceed 100 characters.'),
    slug: z
      .string()
      .min(1, 'Slug is required.')
      .max(100, 'Slug must not exceed 100 characters.')
      .regex(
        slugPattern,
        'Slug must contain only lowercase letters, digits, and single hyphens between segments.'
      ),
    timeZoneId: z
      .string()
      .trim()
      .min(1, 'Time zone is required.')
      .refine(isValidIanaTimeZone, 'Time zone must be a valid IANA time zone identifier.'),
    currencyCode: z
      .string()
      .trim()
      .min(1, 'Currency code is required.')
      .max(10, 'Currency code must not exceed 10 characters.'),
    currencySymbol: z
      .string()
      .trim()
      .min(1, 'Currency symbol is required.')
      .max(5, 'Currency symbol must not exceed 5 characters.'),
    bio: z.string().max(2000, 'Bio must not exceed 2,000 characters.'),
    logoUrl: z
      .string()
      .trim()
      .refine(
        (value) => {
          if (!value) return true;
          try {
            const url = new URL(value);
            return url.protocol === 'http:' || url.protocol === 'https:';
          } catch {
            return false;
          }
        },
        'Logo URL must be an absolute HTTP or HTTPS URL.'
      )
      .max(2048, 'Logo URL must not exceed 2,048 characters.'),
    category: z.string().trim().max(100, 'Category must not exceed 100 characters.'),
    address: z.string().trim().max(500, 'Address must not exceed 500 characters.'),
    phone: z
      .string()
      .trim()
      .max(32, 'Phone must not exceed 32 characters.')
      .refine(
        (value) => {
          if (!value) return true;
          const digitCount = (value.match(/[0-9]/g) ?? []).length;
          return digitCount >= 7 && digitCount <= 15 && phonePattern.test(value);
        },
        'Phone must be a valid international telephone number.'
      ),
    email: z
      .string()
      .trim()
      .max(256, 'Email must not exceed 256 characters.')
      .refine((value) => !value || emailPattern.test(value), 'Email must be a valid business contact email address.'),
  })
  .superRefine((value, context) => {
    if (Boolean(value.currencyCode.trim()) !== Boolean(value.currencySymbol.trim())) {
      context.addIssue({
        code: 'custom',
        path: ['currencyCode'],
        message: 'Currency code and currency symbol must be provided together.',
      });
      context.addIssue({
        code: 'custom',
        path: ['currencySymbol'],
        message: 'Currency code and currency symbol must be provided together.',
      });
    }
  });

export type BusinessProfileFormValues = z.infer<typeof businessProfileSchema>;

export function profileToFormValues(profile: BusinessProfile): BusinessProfileFormValues {
  return {
    name: profile.name,
    slug: profile.slug,
    timeZoneId: profile.timeZoneId,
    currencyCode: profile.currencyCode,
    currencySymbol: profile.currencySymbol,
    bio: profile.bio ?? '',
    logoUrl: profile.logoUrl ?? '',
    category: profile.category ?? '',
    address: profile.address ?? '',
    phone: profile.phone ?? '',
    email: profile.email ?? '',
  };
}

export function formValuesToRequest(values: BusinessProfileFormValues): UpdateBusinessProfileRequest {
  return {
    name: values.name.trim(),
    slug: values.slug,
    timeZoneId: values.timeZoneId.trim(),
    currencyCode: values.currencyCode.trim(),
    currencySymbol: values.currencySymbol.trim(),
    bio: values.bio.trim(),
    logoUrl: values.logoUrl.trim(),
    category: values.category.trim(),
    address: values.address.trim(),
    phone: values.phone.trim(),
    email: values.email.trim(),
  };
}

export function useBusinessProfile() {
  return useQuery<BusinessProfile, ApiClientError>({
    queryKey: businessProfileQueryKey,
    queryFn: () => apiClient<BusinessProfile>('/api/v1/business-profile'),
  });
}

export function useUpdateBusinessProfile(queryClient: QueryClient) {
  return useMutation<BusinessProfile, ApiClientError, UpdateBusinessProfileRequest>({
    mutationFn: (request) =>
      apiClient<BusinessProfile>('/api/v1/business-profile', {
        method: 'PUT',
        body: request,
      }),
    onSuccess: (profile) => {
      queryClient.setQueryData(businessProfileQueryKey, profile);
    },
  });
}

export function getApiFieldErrors(error: unknown): Record<string, string> {
  if (!(error instanceof Error) || !('problemDetails' in error)) return {};

  const problemDetails = (error as ApiClientError).problemDetails as ProblemDetails | undefined;
  const errors = problemDetails?.errors;
  if (!errors) return {};

  return Object.fromEntries(
    Object.entries(errors).map(([key, messages]) => [
      key.charAt(0).toLowerCase() + key.slice(1),
      messages[0] ?? 'Please check this field.',
    ])
  );
}

export function getPublicBookingUrl(slug: string, origin?: string): string | null {
  if (!slug) return null;

  const configuredOrigin = process.env.NEXT_PUBLIC_PUBLIC_APP_URL?.trim();
  const candidate = configuredOrigin || origin || (typeof window !== 'undefined' ? window.location.origin : undefined);
  if (!candidate) return null;

  try {
    const parsed = new URL(candidate);
    if (parsed.protocol !== 'http:' && parsed.protocol !== 'https:') return null;
    return `${parsed.origin}/b/${encodeURIComponent(slug)}`;
  } catch {
    return null;
  }
}

export function getInitials(value: string) {
  const initials = value
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0]?.toUpperCase() ?? '')
    .join('');
  return initials || 'BO';
}
