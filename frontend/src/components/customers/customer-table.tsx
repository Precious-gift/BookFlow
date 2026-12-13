import type { Customer } from '@/lib/customers';
import { CustomerPhone } from './customer-phone';

export function CustomerTable({ items, onSelect }: { items: Customer[]; onSelect: (customer: Customer) => void }) {
  return <table className="w-full table-fixed text-left text-sm"><caption className="sr-only">Customer directory</caption>
    <thead className="border-b border-border bg-surface-secondary text-xs uppercase text-text-secondary"><tr>
      <th scope="col" className="w-[28%] p-4">Customer</th><th scope="col" className="w-[25%] p-4">Phone number</th><th scope="col" className="p-4">Email address</th>
    </tr></thead><tbody className="divide-y divide-border">{items.map(customer => <tr key={customer.id} className="hover:bg-primary-subtle focus-within:bg-primary-subtle">
      <th scope="row" className="p-4 align-top font-medium"><button type="button" className="min-h-11 break-words text-left text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-primary" aria-label={`Open customer profile for ${customer.name}`} onClick={() => onSelect(customer)}>{customer.name}<span aria-hidden="true" className="ml-2">↗</span></button></th>
      <td className="p-4 align-top"><CustomerPhone customer={customer} /></td>
      <td className="break-all p-4 align-top text-text-secondary">{customer.email || 'No email provided'}</td>
    </tr>)}</tbody></table>;
}
