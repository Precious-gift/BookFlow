import type { Customer } from '@/lib/customers';
import { CustomerPhone } from './customer-phone';

export function CustomerCard({ customer, onSelect }: { customer: Customer; onSelect: (customer: Customer) => void }) {
  return <li className="rounded-lg border border-border bg-surface p-4 shadow-xs">
    <button type="button" aria-label={`Open customer profile for ${customer.name}`} onClick={() => onSelect(customer)} className="min-h-11 w-full break-words text-left font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-primary">{customer.name}<span aria-hidden="true" className="ml-2">↗</span></button>
    <dl className="mt-3 space-y-3 text-sm"><div><dt className="mb-1 text-xs text-text-secondary">Phone number</dt><dd><CustomerPhone customer={customer} /></dd></div>
      <div><dt className="mb-1 text-xs text-text-secondary">Email address</dt><dd className="break-all">{customer.email || 'No email provided'}</dd></div></dl>
  </li>;
}
