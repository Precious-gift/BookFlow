import { useId } from 'react';
import { Button } from '@/components/ui/button';
import type { WorkingPeriod } from '@/lib/availability';
import { rowErrors, type ScheduleErrors } from '@/lib/validations/availability';

const weekdays = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const inputStyle = 'min-h-11 min-w-0 w-full rounded-lg border border-border bg-surface-secondary px-2 text-sm';

export function SplitShiftRow({ row, label, errors, onChange, onRemove }: {
  row: WorkingPeriod; label: string; errors: string[];
  onChange: (row: WorkingPeriod) => void; onRemove: () => void;
}) {
  const errorId = useId();
  function changeTime(field: 'startTime' | 'endTime', value: string) {
    onChange({ ...row, [field]: value.length === 5 ? value + ':00' : value });
  }
  return <div className="space-y-1">
    <div className="flex flex-wrap items-end gap-x-3 gap-y-1">
      {(['startTime', 'endTime'] as const).map((field) => {
        const end = field === 'endTime';
        const name = end ? 'Closes' : 'Opens';
        return <label key={field} className="min-w-0 flex-1 basis-28 text-xs text-text-secondary sm:max-w-40">
          {name}
          <input type="time" step="60" className={inputStyle} aria-label={`${label} ${name}`}
            aria-describedby={errors.length ? errorId : undefined}
            value={row[field].slice(0, 5)} disabled={end && row.endsAtMidnight}
            onChange={e => changeTime(field, e.target.value)} />
        </label>;
      })}
      <label className="flex min-h-11 items-center gap-2 text-xs">
        <input type="checkbox" checked={row.endsAtMidnight} aria-label={`${label} ends at midnight`}
          onChange={e => onChange({ ...row, endsAtMidnight: e.target.checked, endTime: e.target.checked ? '00:00:00' : row.endTime })} />
        Ends at midnight
      </label>
      <Button size="sm" variant="ghost" onClick={onRemove} aria-label={`Remove ${label}`}>Remove</Button>
    </div>
    {row.endsAtMidnight && /^00:00:00(?:\.0+)?$/.test(row.startTime) && <p className="text-xs text-primary">Full day · 24 hours</p>}
    {errors.length > 0 && <p role="alert" id={errorId} className="text-xs text-status-cancelled-text">{[...new Set(errors)].join(' ')}</p>}
  </div>;
}

export function WorkingHoursGrid({ rows, errors, onChange }: {
  rows: WorkingPeriod[]; errors: ScheduleErrors; onChange: (rows: WorkingPeriod[]) => void;
}) {
  function add(dayOfWeek: number, first: boolean) {
    onChange([...rows, { dayOfWeek, startTime: first ? '09:00:00' : '', endTime: first ? '17:00:00' : '', endsAtMidnight: false }]);
  }
  return <section className="rounded-xl border border-border bg-surface shadow-xs">
    <header className="border-b border-border p-4 sm:p-6">
      <h2 className="font-semibold">Weekly Working Hours</h2>
      <p className="mt-1 text-sm text-text-secondary">Set recurring opening and closing times for each day.</p>
    </header>
    <div className="divide-y divide-border">{[1, 2, 3, 4, 5, 6, 0].map(day => {
      const name = weekdays[day];
      const shifts = rows.map((row, index) => ({ row, index })).filter(({ row }) => row.dayOfWeek === day);
      const open = shifts.length > 0;
      return <div key={day} className="grid gap-2 px-4 py-3 sm:px-6 xl:grid-cols-[12rem_1fr]">
        <div className="flex items-center justify-between gap-3 self-start xl:pt-1">
          <h3 className="text-sm font-semibold">{name}</h3>
          <button type="button" role="switch" aria-label={name} aria-checked={open}
            className="flex min-h-11 min-w-24 items-center gap-2 rounded text-xs focus-visible:outline-primary"
            onClick={() => open ? onChange(rows.filter(p => p.dayOfWeek !== day)) : add(day, true)}>
            <span className={`flex h-5 w-9 items-center rounded-full px-0.5 ${open ? 'justify-end bg-primary' : 'bg-slate-400'}`}>
              <span className="h-4 w-4 rounded-full bg-white" />
            </span>{open ? 'Open' : 'Closed'}
          </button>
        </div>
        {open ? <div className="min-w-0 space-y-1">
          {shifts.map(({ row, index }, position) => <SplitShiftRow key={row.id ?? position} row={row}
            label={`${name} shift ${position + 1}`} errors={rowErrors(errors, `workingPeriods[${index}]`)}
            onChange={updated => onChange(rows.map((p, i) => i === index ? updated : p))}
            onRemove={() => onChange(rows.filter((_, i) => i !== index))} />)}
          <Button size="sm" variant="ghost" className="text-primary" aria-label={`Add ${name} shift`} onClick={() => add(day, false)}>+ Add shift</Button>
        </div> : <p className="self-center text-xs text-text-muted">Closed all day</p>}
      </div>;
    })}</div>
  </section>;
}
