import type { Metadata } from 'next';
import { RegisterForm } from '@/components/auth/register-form';

export const metadata: Metadata = {
  title: 'Create Account — BookFlow',
  description: 'Register your business on BookFlow to start scheduling appointments and managing clients.',
};

export default function RegisterPage() {
  return (
    <div className="w-full max-w-md mx-auto">
      <RegisterForm />
    </div>
  );
}

