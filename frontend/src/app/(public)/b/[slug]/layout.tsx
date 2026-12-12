import type { Metadata } from 'next';

export const metadata: Metadata = {
  title: 'Book an Appointment | BookFlow',
  description: 'Choose a service and an available appointment time.',
};

export default function PublicBookingLayout({ children }: { children: React.ReactNode }) {
  return <div className="min-h-screen flex flex-col bg-background">
    {children}
    <footer className="mt-auto border-t border-border px-4 py-6 text-center text-xs text-text-secondary">
      Powered by <strong>BookFlow</strong>
    </footer>
  </div>;
}
