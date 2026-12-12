'use client';

import { useMutation, useQuery, type QueryClient } from '@tanstack/react-query';
import { z } from 'zod';
import { apiClient, type ApiClientError } from '@/lib/api-client';

export interface Service {
  id: string;
  name: string;
  durationMinutes: number;
  price: number | string;
  isActive: boolean;
}

export interface ServiceFormValues {
  name: string;
  durationMinutes: string;
  price: string;
  isActive: boolean;
}

export interface ServiceMutationRequest {
  name: string;
  durationMinutes: number;
  /** A decimal string is retained until request serialization to avoid cent loss. */
  price: string;
  isActive: boolean;
}

export const servicesQueryKey = ['/api/v1/services'] as const;

const decimalPattern = /^(?:0|[1-9]\d*)(?:\.\d{1,2})?$/;
const integerPattern = /^(?:0|[1-9]\d*)$/;
const maximumPrice = '9999999999999999.99';

function normalizeDecimal(value: string) {
  const [integerPart, fractionPart = ''] = value.split('.');
  return `${integerPart.replace(/^0+(?=\d)/, '')}.${fractionPart.padEnd(2, '0')}`;
}

function isWithinPriceRange(value: string) {
  const normalized = normalizeDecimal(value);
  const [integerPart, fractionPart] = normalized.split('.');
  const [maximumInteger, maximumFraction] = maximumPrice.split('.');

  if (integerPart.length !== maximumInteger.length) {
    return integerPart.length < maximumInteger.length;
  }

  if (integerPart !== maximumInteger) {
    return integerPart < maximumInteger;
  }

  return fractionPart <= maximumFraction;
}

export const serviceFormSchema = z.object({
  name: z
    .string()
    .trim()
    .min(1, 'Service name is required.')
    .max(100, 'Service name must not exceed 100 characters.'),
  durationMinutes: z
    .string()
    .trim()
    .min(1, 'Duration in minutes is required.')
    .refine((value) => integerPattern.test(value), 'Duration must be a whole number of minutes.')
    .refine((value) => {
      if (!integerPattern.test(value)) return true;
      const duration = Number(value);
      return duration >= 5 && duration <= 1440;
    }, 'Duration must be between 5 and 1440 minutes.'),
  price: z
    .string()
    .trim()
    .min(1, 'Price is required.')
    .refine((value) => decimalPattern.test(value), 'Price must be a non-negative number with up to two decimals.')
    .refine((value) => !decimalPattern.test(value) || isWithinPriceRange(value), 'Price exceeds the supported monetary range.'),
  isActive: z.boolean({ message: 'Active status is required.' }),
});

export function serviceToFormValues(service: Service): ServiceFormValues {
  return {
    name: service.name,
    durationMinutes: String(service.durationMinutes),
    price: typeof service.price === 'number' ? service.price.toFixed(2) : service.price,
    isActive: service.isActive,
  };
}

export function emptyServiceFormValues(): ServiceFormValues {
  return { name: '', durationMinutes: '', price: '', isActive: true };
}

export function formValuesToRequest(values: ServiceFormValues): ServiceMutationRequest {
  const parsed = serviceFormSchema.parse(values);
  return {
    name: parsed.name,
    durationMinutes: Number(parsed.durationMinutes),
    price: normalizeDecimal(parsed.price),
    isActive: parsed.isActive,
  };
}

export function getServiceFormErrors(error: z.ZodError | undefined): Record<string, string> {
  if (!error) return {};
  return error.issues.reduce<Record<string, string>>((fieldErrors, issue) => {
    const field = String(issue.path[0]);
    if (!fieldErrors[field]) fieldErrors[field] = issue.message;
    return fieldErrors;
  }, {});
}

/**
 * Encodes price as a JSON number literal instead of first converting it to a
 * JavaScript Number. This keeps valid decimal(18,2) input exact on the wire.
 */
export function serializeServiceMutationRequest(request: ServiceMutationRequest): string {
  const priceLiteral = request.price.endsWith('.00') ? request.price.slice(0, -3) : request.price;
  return JSON.stringify({
    name: request.name,
    durationMinutes: request.durationMinutes,
    price: priceLiteral,
    isActive: request.isActive,
  }).replace(/"price":"([^\"]+)"/, '"price":$1');
}

function replaceService(queryClient: QueryClient, service: Service, addIfMissing: boolean) {
  queryClient.setQueryData<Service[]>(servicesQueryKey, (current = []) => {
    const existing = current.some((candidate) => candidate.id === service.id);
    const next = existing
      ? current.map((candidate) => (candidate.id === service.id ? service : candidate))
      : addIfMissing ? [...current, service] : current;

    return [...next].sort((left, right) => left.name.localeCompare(right.name) || left.id.localeCompare(right.id));
  });
}

export function useServices() {
  return useQuery<Service[], ApiClientError>({
    queryKey: servicesQueryKey,
    queryFn: () => apiClient<Service[]>('/api/v1/services'),
  });
}

export function useCreateService(queryClient: QueryClient) {
  return useMutation<Service, ApiClientError, ServiceMutationRequest>({
    mutationFn: (request) =>
      apiClient<Service>('/api/v1/services', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: serializeServiceMutationRequest(request),
      }),
    onSuccess: (service) => replaceService(queryClient, service, true),
  });
}

export function useUpdateService(queryClient: QueryClient) {
  return useMutation<Service, ApiClientError, { id: string; request: ServiceMutationRequest }>({
    mutationFn: ({ id, request }) =>
      apiClient<Service>(`/api/v1/services/${id}`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: serializeServiceMutationRequest(request),
      }),
    onSuccess: (service) => replaceService(queryClient, service, false),
  });
}

export function getServiceErrorMessage(error: unknown, fallback: string) {
  if (error instanceof Error && error.message) return error.message;
  return fallback;
}

export function formatServicePrice(price: number | string, currencyCode: string, currencySymbol: string) {
  const rawPrice = typeof price === 'number' ? price.toFixed(2) : price;
  const [integerPart, fractionPart = ''] = rawPrice.split('.');
  const formattedInteger = integerPart.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  const amount = `${formattedInteger}.${fractionPart.padEnd(2, '0').slice(0, 2)}`;
  return `${currencySymbol}${amount} ${currencyCode}`;
}
