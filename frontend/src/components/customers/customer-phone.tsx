import { formatCustomerPhone, type Customer } from '@/lib/customers';

export function CustomerPhone({ customer }: { customer: Customer }) {
  return <div className="space-y-1"><span className="block break-all font-mono text-sm">{formatCustomerPhone(customer)}</span>
    <span className={`inline-flex items-center gap-1 text-xs ${customer.isPhoneValid ? 'text-text-secondary' : 'text-status-pending-text'}`}>
      <span aria-hidden="true">{customer.isPhoneValid ? '✓' : '⚠'}</span>{customer.isPhoneValid ? 'Valid phone format' : 'Invalid phone format'}
    </span></div>;
}
