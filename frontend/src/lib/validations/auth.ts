import { z } from 'zod';

/**
 * Zod validation schema for Business Owner Registration (AUTH-01 / T-10).
 * Strictly matches backend RegisterRequest constraints, ASP.NET Core Identity configuration,
 * and ADR-0006.
 *
 * Backend Constraints:
 * - Email: Required, valid email format, max 256 characters.
 * - Password: Required, minimum 6 characters, requires at least one uppercase letter,
 *   at least one lowercase letter, at least one digit, and at least one non-alphanumeric character.
 *   (matches Program.cs AddIdentityCore password options).
 * - BusinessName: Required, max 100 characters.
 */
export const registerSchema = z.object({
  businessName: z
    .string()
    .trim()
    .min(1, 'Business name is required.')
    .max(100, 'Business name must not exceed 100 characters.'),
  email: z
    .string()
    .trim()
    .min(1, 'Email is required.')
    .max(256, 'Email must not exceed 256 characters.')
    .email('Invalid email format.'),
  password: z
    .string()
    .min(1, 'Password is required.')
    .min(6, 'Password must be at least 6 characters.')
    .regex(/[A-Z]/, 'Password must contain at least one uppercase letter.')
    .regex(/[a-z]/, 'Password must contain at least one lowercase letter.')
    .regex(/[0-9]/, 'Password must contain at least one digit.')
    .regex(/[^a-zA-Z0-9]/, 'Password must contain at least one special character.'),
});

export type RegisterFormValues = z.infer<typeof registerSchema>;

/**
 * Login validation mirrors the backend LoginRequest contract. The backend only
 * requires a non-empty password, so the sign-in form does not apply the
 * stronger password composition rules used during registration.
 */
export const loginSchema = z.object({
  email: z
    .string()
    .trim()
    .min(1, 'Email is required.')
    .max(256, 'Email must not exceed 256 characters.')
    .email('Invalid email format.'),
  password: z.string().min(1, 'Password is required.'),
});

export type LoginFormValues = z.infer<typeof loginSchema>;
