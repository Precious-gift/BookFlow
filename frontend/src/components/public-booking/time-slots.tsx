import { Fragment } from 'react';
import { dateLabel, labelSlots, slotKey, type Slot } from '@/lib/public-booking';

type Props = {
  date: string | null; labels: ReturnType<typeof labelSlots>; selected: Slot | null; zone: string;
  onSelect: (slot: Slot) => void;
};

export function TimeSlots({ date, labels, selected, zone, onSelect }: Props) {
  return <section className="panel" aria-label="Available times">
    <h3>{date ? dateLabel(date) : 'Available times'}</h3>
    <p className="muted">{date ? 'Times shown in ' + zone : 'Choose an available date to see appointment times.'}</p>
    {date && <fieldset className="slots"><legend className="sr-only">Select a time</legend>
      {labels.map(({ slot, start, end, period }, index) => <Fragment key={slotKey(slot)}>
        {labels[index - 1]?.period !== period && <h4 className="slot-period">{period}</h4>}
        <label className="chip">
        <input type="radio" name="appointment-time" value={slotKey(slot)}
          checked={!!selected && slotKey(selected) === slotKey(slot)} onChange={() => onSelect(slot)} />
        <span><strong>{start}</strong><small>Until {end}</small></span>
      </label></Fragment>)}
    </fieldset>}
  </section>;
}
