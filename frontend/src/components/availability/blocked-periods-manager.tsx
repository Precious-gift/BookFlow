import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import type { UnavailablePeriod } from '@/lib/availability';
import { businessLocalToUtc, localMinute, periodStatus } from '@/lib/availability-time';
import { rowErrors, validateBlocks, type ScheduleErrors } from '@/lib/validations/availability';

interface BlockProps {
  rows: UnavailablePeriod[];
  originals: UnavailablePeriod[];
  zone: string;
  onChange: (rows: UnavailablePeriod[]) => void;
}

function BlockForm({ rows, originals, zone, index, onChange, onClose }: BlockProps & { index: number; onClose: () => void }) {
  const dialog = useRef<HTMLDialogElement>(null);
  const row = rows[index];
  const initialStart = row ? localMinute(row.startDateTime, zone) : '';
  const initialEnd = row ? localMinute(row.endDateTime, zone) : '';
  const [start, setStart] = useState(initialStart);
  const [end, setEnd] = useState(initialEnd);
  const [reason, setReason] = useState(row?.reason ?? '');
  const [errors, setErrors] = useState<ScheduleErrors>({});
  useEffect(() => {
    const node = dialog.current!;
    const trigger = document.activeElement;
    node.showModal();
    return () => {
      node.close();
      if (trigger instanceof HTMLElement && trigger.isConnected) trigger.focus();
    };
  }, []);
  const path = `unavailablePeriods[${index}]`;

  function submit() {
    const issues: ScheduleErrors = {};
    function convert(value: string, initial: string, field: 'startDateTime' | 'endDateTime') {
      if (row && value === initial) return row[field];
      try { return businessLocalToUtc(value, zone); }
      catch (error) { issues[path + '.' + field] = (error as Error).message; return ''; }
    }
    const next = { ...row, startDateTime: convert(start, initialStart, 'startDateTime'), endDateTime: convert(end, initialEnd, 'endDateTime'), reason: reason.trim() || null };
    const proposed = [...rows];
    proposed[index] = next;
    if (!Object.keys(issues).length) Object.assign(issues, validateBlocks(proposed, originals, new Date().toISOString()));
    if (Object.keys(issues).length) { setErrors(issues); return; }
    onChange(proposed);
    onClose();
  }

  return <dialog ref={dialog} aria-labelledby="block-form-title" onCancel={onClose}
    className="fixed inset-0 m-auto max-h-[90dvh] w-[calc(100%-2rem)] max-w-lg overflow-y-auto rounded-xl border border-border bg-surface p-5 text-text-primary shadow-xl backdrop:bg-slate-900/50">
    <form noValidate onSubmit={e => { e.preventDefault(); submit(); }} className="space-y-4">
      <h2 id="block-form-title" className="text-lg font-semibold">{row ? 'Edit blocked period' : 'Add blocked period'}</h2>
      <p className="text-sm text-text-secondary">Business timezone · {zone}</p>
      {(['Start', 'End'] as const).map(label => {
        const isStart = label === 'Start';
        const fieldError = errors[path + (isStart ? '.startDateTime' : '.endDateTime')];
        return <label key={label} className="block text-sm font-medium">{label} date and time
          <input type="datetime-local" step="60" value={isStart ? start : end}
            onChange={e => (isStart ? setStart : setEnd)(e.target.value)}
            className="mt-1 block min-h-11 w-full min-w-0 rounded-lg border border-border px-2"
            aria-invalid={Boolean(fieldError)} />
          {fieldError && <span role="alert" className="text-xs text-status-cancelled-text">{fieldError}</span>}
        </label>;
      })}
      <label className="block text-sm font-medium">Reason (optional)
        <textarea value={reason} onChange={e => setReason(e.target.value)} rows={3}
          className="mt-1 block w-full rounded-lg border border-border p-2" />
      </label>
      {Object.entries(errors).filter(([key]) => key !== path + '.startDateTime' && key !== path + '.endDateTime').map(([key, msg]) =>
        <p key={key} role="alert" className="text-sm text-status-cancelled-text">{msg}</p>)}
      <div className="flex flex-wrap justify-end gap-2">
        <Button variant="secondary" onClick={onClose}>Cancel</Button>
        <Button type="submit">{row ? 'Update period' : 'Add period'}</Button>
      </div>
    </form>
  </dialog>;
}

export function BlockedPeriodsManager({ rows, originals, zone, onChange, now, errors, editing, onEdit }: BlockProps & {
  now: string; errors: ScheduleErrors; editing: number | null; onEdit: (index: number | null) => void;
}) {
  return <section className="rounded-xl border border-border bg-surface shadow-xs">
    <header className="flex flex-wrap items-center justify-between gap-3 border-b border-border p-4 sm:p-6">
      <div><h2 className="font-semibold">Custom Unavailable Periods</h2>
        <p className="mt-1 text-sm text-text-secondary">Block specific dates and times in your weekly schedule.</p></div>
      <Button size="sm" onClick={() => onEdit(rows.length)}>+ Add blocked period</Button>
    </header>
    {rows.length === 0 && <p className="p-6 text-sm text-text-secondary">No blocked periods scheduled.</p>}
    <ul className="divide-y divide-border">{rows.map((row, index) => {
      const original = row.id && originals.find(p => p.id === row.id);
      const status = periodStatus(original || row, now);
      const editable = !original || status === 'Upcoming';
      const messages = rowErrors(errors, `unavailablePeriods[${index}]`);
      return <li key={row.id ?? index} className="grid items-center gap-3 p-4 text-sm sm:px-6 lg:grid-cols-[minmax(0,1.6fr)_minmax(0,1fr)_auto]">
        <div><span className="rounded bg-primary-subtle px-2 py-1 text-xs font-semibold text-primary">{status}</span>
          <p className="mt-2">{localMinute(row.startDateTime, zone).replace('T', ' ')} – {localMinute(row.endDateTime, zone).replace('T', ' ')}</p></div>
        <p className="break-words text-text-secondary">{row.reason || 'No reason provided'}</p>
        {editable ? <div className="flex flex-wrap gap-1"><Button size="sm" variant="ghost" onClick={() => onEdit(index)}>Edit</Button>
          <Button size="sm" variant="ghost" className="text-status-cancelled-text" onClick={() => onChange(rows.filter((_, i) => i !== index))}>Remove</Button></div>
          : <span className="text-xs text-text-muted">Read-only · already started</span>}
        {messages.map(msg => <p key={msg} role="alert" className="text-xs text-status-cancelled-text">{msg}</p>)}
      </li>;
    })}</ul>
    {editing !== null && <BlockForm rows={rows} originals={originals} zone={zone} index={editing} onChange={onChange} onClose={() => onEdit(null)} />}
  </section>;
}
