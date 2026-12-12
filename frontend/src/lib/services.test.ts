import { describe, expect, it } from 'vitest';
import { serviceFormSchema, serializeServiceMutationRequest } from './services';

const base = { name: 'Consultation', durationMinutes: '30', price: '25.00', isActive: true };

describe('service catalog validation and serialization', () => {
  it('enforces inclusive duration boundaries and rejects decimals', () => {
    expect(serviceFormSchema.safeParse({ ...base, durationMinutes: '4' }).success).toBe(false);
    expect(serviceFormSchema.safeParse({ ...base, durationMinutes: '5' }).success).toBe(true);
    expect(serviceFormSchema.safeParse({ ...base, durationMinutes: '1440' }).success).toBe(true);
    expect(serviceFormSchema.safeParse({ ...base, durationMinutes: '1441' }).success).toBe(false);
    expect(serviceFormSchema.safeParse({ ...base, durationMinutes: '30.5' }).success).toBe(false);
    expect(serviceFormSchema.safeParse({ ...base, durationMinutes: '' }).success).toBe(false);
  });

  it('accepts zero and two-decimal prices but rejects negative, over-precise, and oversized values', () => {
    expect(serviceFormSchema.safeParse({ ...base, price: '0' }).success).toBe(true);
    expect(serviceFormSchema.safeParse({ ...base, price: '25.99' }).success).toBe(true);
    expect(serviceFormSchema.safeParse({ ...base, price: '-1' }).success).toBe(false);
    expect(serviceFormSchema.safeParse({ ...base, price: '25.999' }).success).toBe(false);
    expect(serviceFormSchema.safeParse({ ...base, price: '10000000000000000.00' }).success).toBe(false);
    expect(serviceFormSchema.safeParse({ ...base, price: '' }).success).toBe(false);
  });

  it('keeps a maximum-range decimal exact in the JSON request body', () => {
    const body = serializeServiceMutationRequest({
      name: 'Premium', durationMinutes: 1440, price: '9999999999999999.99', isActive: true,
    });
    expect(body).toContain('"price":9999999999999999.99');
    expect(JSON.parse(body).price).toBe(10000000000000000);
  });
});
