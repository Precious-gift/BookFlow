import React from 'react';
import Link from 'next/link';

export default function AuthLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  return (
    <div className="min-h-screen bg-background text-text-primary flex flex-col justify-between selection:bg-primary-subtle selection:text-primary">
      {/* Top Navigation Header */}
      <header className="w-full py-4 sm:py-6 px-4 sm:px-8 border-b border-border/60 bg-surface/80 backdrop-blur-xs">
        <div className="max-w-5xl mx-auto flex items-center justify-between">
          <Link
            href="/"
            className="flex items-center gap-2.5 group focus:outline-none focus:ring-2 focus:ring-primary rounded-lg"
            aria-label="BookFlow Home"
          >
            <div className="h-8 w-8 rounded-lg bg-primary text-white flex items-center justify-center font-bold text-sm shadow-xs select-none group-hover:bg-primary-hover transition-colors">
              <svg
                className="w-4 h-4 text-white"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth="2.5"
                strokeLinecap="round"
                strokeLinejoin="round"
                aria-hidden="true"
              >
                <path d="M4 19.5v-15A2.5 2.5 0 0 1 6.5 2H20v20H6.5a2.5 2.5 0 0 1-2.5-2.5Z" />
                <path d="M6 6h10" />
                <path d="M6 10h10" />
                <path d="m9 16 2 2 4-4" />
              </svg>
            </div>
            <span className="text-lg font-bold tracking-tight text-text-primary">
              BookFlow
            </span>
          </Link>

          <Link
            href="/"
            className="inline-flex items-center gap-1.5 text-text-secondary hover:text-text-primary text-sm font-medium transition-colors focus:outline-none focus:ring-2 focus:ring-primary rounded-md px-2 py-1"
          >
            <svg
              className="w-4 h-4"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <line x1="19" y1="12" x2="5" y2="12" />
              <polyline points="12 19 5 12 12 5" />
            </svg>
            <span>Back to home</span>
          </Link>
        </div>
      </header>

      {/* Main Centered Content */}
      <main className="w-full flex-1 flex flex-col items-center justify-center px-4 py-8 sm:py-12">
        {children}
      </main>

      {/* Minimal Footer */}
      <footer className="w-full py-4 px-4 sm:px-8 text-center text-xs text-text-muted">
        <p>&copy; 2026 BookFlow. All rights reserved.</p>
      </footer>
    </div>
  );
}
