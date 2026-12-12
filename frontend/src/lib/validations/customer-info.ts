import { z } from 'zod';

// The region is an explicit ISO 3166-1 alpha-2 input for future normalization.
// The phone itself is intentionally retained verbatim and is not normalized here.
export const customerInfoSchema = z.object({
  fullName: z.string().refine(value => value.trim().length > 0, 'Full Name is required.')
    .max(100, 'Full Name must not exceed 100 characters.'),
  phone: z.string().refine(value => value.trim().length > 0, 'Phone Number is required.')
    .refine(value => !/(?:ext\.?|extension|x|#)\s*\d+\s*$/i.test(value), 'Phone extensions are not supported.'),
  phoneRegion: z.string().regex(/^[A-Z]{2}$/, 'Choose a country or region.'),
  email: z.union([z.literal(''), z.string().trim().max(256, 'Email must not exceed 256 characters.')
    .email('Enter a valid email address.')]),
});

export type CustomerInfo = z.infer<typeof customerInfoSchema>;
