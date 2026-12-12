const formatters = new Map<string, Intl.DateTimeFormat>();

function formatter(zone: string) {
  let value = formatters.get(zone);
  if (!value) {
    value = new Intl.DateTimeFormat('en-GB', {
      timeZone: zone, calendar: 'iso8601', numberingSystem: 'latn', hourCycle: 'h23',
      year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit',
    });
    formatters.set(zone, value);
  }
  return value;
}

function localSeconds(instant: number, zone: string) {
  const parts = Object.fromEntries(formatter(zone).formatToParts(instant).map(p => [p.type, p.value]));
  return `${parts.year.padStart(4, '0')}-${parts.month}-${parts.day}T${parts.hour}:${parts.minute}:${parts.second}`;
}

export function localMinute(utc: string, zone: string) {
  return localSeconds(Date.parse(utc), zone).slice(0, 16);
}

// Probe IANA offsets on both sides of a possible transition. Accept only
// instants that round-trip to the requested civil time through that same zone.
export function businessLocalToUtc(local: string, zone: string) {
  const nominal = Date.parse(local + ':00Z');
  if (!/^\d{4}-\d\d-\d\dT\d\d:\d\d$/.test(local) || !Number.isFinite(nominal)
      || new Date(nominal).toISOString().slice(0, 16) !== local) {
    throw new Error('Choose a valid date and time.');
  }
  const matches = new Set<number>();
  for (const hours of [-36, 0, 36]) {
    const probe = nominal + hours * 3_600_000;
    const offset = Date.parse(localSeconds(probe, zone) + 'Z') - probe;
    const candidate = nominal - offset;
    if (localSeconds(candidate, zone) === local + ':00') matches.add(candidate);
  }
  if (!matches.size) throw new Error('This time does not exist in the business timezone. Choose another time.');
  if (matches.size > 1) throw new Error('This time occurs twice in the business timezone. Choose an unambiguous time.');
  return new Date([...matches][0]).toISOString();
}

// Fixed-width keys compare every SQL datetime2(7) tick without a Date round trip.
export function utcKey(value: string) {
  return value.slice(0, 19) + '.' + value.slice(19, -1).replace('.', '').padEnd(7, '0');
}

export function periodStatus(period: { startDateTime: string; endDateTime: string }, now: string) {
  if (utcKey(period.endDateTime) <= utcKey(now)) return 'Completed';
  return utcKey(period.startDateTime) <= utcKey(now) ? 'Ongoing' : 'Upcoming';
}
