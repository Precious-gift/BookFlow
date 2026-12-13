export function CRMSearchBar({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  return <div className="rounded-xl border border-border bg-surface p-3 shadow-xs"><label htmlFor="crm-search" className="sr-only">Search customers</label>
    <div className="flex gap-2"><input id="crm-search" type="search" maxLength={256} value={value} onChange={event => onChange(event.target.value)} placeholder="Search by name, phone or email" aria-describedby="crm-search-help" className="min-h-11 min-w-0 flex-1 rounded-lg border border-border bg-background px-3 text-sm focus-visible:outline-2 focus-visible:outline-primary" />
      {value && <button type="button" onClick={() => onChange('')} className="min-h-11 rounded-lg px-3 text-sm text-primary focus-visible:outline-2 focus-visible:outline-primary">Clear</button>}</div>
    <p id="crm-search-help" className="mt-2 text-xs text-text-secondary">Search all customers by name, phone number or email.</p>
  </div>;
}
