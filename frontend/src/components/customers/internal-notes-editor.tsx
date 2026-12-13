import { Button } from '@/components/ui/button';

export function InternalNotesEditor({ value, dirty, disabled, pending, onChange, onSave }: {
  value: string; dirty: boolean; disabled: boolean; pending: boolean; onChange: (value: string) => void; onSave: () => void;
}) {
  return <section aria-labelledby="internal-notes-title">
    <h3 id="internal-notes-title" className="font-semibold">Internal notes</h3>
    <p id="notes-privacy" className="mt-1 text-xs text-text-secondary">Private · owner-only. Customers cannot see these notes. Changes are saved only when you click Save notes.</p>
    <label htmlFor="internal-notes" className="mt-3 block text-sm">Private notes</label>
    <textarea id="internal-notes" aria-describedby="notes-privacy notes-counter" value={value} maxLength={2000} rows={5} disabled={pending}
      onChange={event => onChange(event.target.value.slice(0, 2000))} className="mt-2 w-full resize-y rounded-lg border border-border bg-surface p-3 text-sm focus-visible:outline-primary" />
    <div className="mt-2 flex flex-wrap items-center justify-between gap-3"><p id="notes-counter" className="text-xs text-text-secondary">{value.length} / 2000{dirty ? ' · Unsaved changes' : ''}</p><Button disabled={disabled || !dirty} loading={pending} onClick={onSave}>Save notes</Button></div>
  </section>;
}
