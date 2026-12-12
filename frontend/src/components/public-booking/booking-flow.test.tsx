import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import BookingFlowClient from '@/app/(public)/b/[slug]/booking-flow-client';
import { catalogQuery, slotKey, type Availability, type PublicService } from '@/lib/public-booking';

const profile = { name: 'Cedar Studio', slug: 'cedar', timeZoneId: 'America/New_York', currencyCode: 'CAD', currencySymbol: '$', bio: null, logoUrl: null };
const services = [{ id: 'one', name: 'Consultation', durationMinutes: 90, price: 56.5 },
  { id: 'two', name: 'Follow up', durationMinutes: 30, price: 20 }];
const fold = [
  { startTimeUtc: '2027-11-07T05:00:00.0000001Z', endTimeUtc: '2027-11-07T06:30:00.0000001Z' },
  { startTimeUtc: '2027-11-07T06:00:00.0000001Z', endTimeUtc: '2027-11-07T07:30:00.0000001Z' },
];
const month = { timeZoneId: 'America/New_York', days: [
  { date: '2027-11-06', slots: [] }, { date: '2027-11-07', slots: fold },
  { date: '2027-11-08', slots: [{ startTimeUtc: '2027-11-08T13:00:00Z', endTimeUtc: '2027-11-08T14:30:00Z' }] },
] };
const respond = (value: unknown, status = 200) => new Response(JSON.stringify(value), { status, headers: {
  'content-type': status >= 400 ? 'application/problem+json' : 'application/json' } });
let client: QueryClient;
let catalog: PublicService[];
let result: Availability;
let fetcher: ReturnType<typeof vi.fn<typeof fetch>>;
const review = () => screen.getByRole('button', { name: /Continue to Customer Information/ });
const next = () => screen.getByRole('button', { name: /Continue to Date/ });
const seventh = () => screen.findByRole('button', { name: /November 7, 2027, 2 slots/ });
function view(slug = 'cedar') {
  return <QueryClientProvider client={client}><BookingFlowClient slug={slug} /></QueryClientProvider>;
}
async function enter() {
  fireEvent.click(await screen.findByRole('radio', { name: /Consultation/ }));
  fireEvent.click(next());
}
const requestPaths = () => fetcher.mock.calls.map(args => String(args[0]));
beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date('2027-11-06T16:00:00Z'));
  client = new QueryClient({ defaultOptions: { queries: { gcTime: Infinity, retryDelay: 0 } } });
  catalog = [...services];
  result = month;
  fetcher = vi.fn<typeof fetch>(async path => respond(String(path).includes('/availability?') ? result :
    String(path).endsWith('/services') ? catalog : profile));
  vi.stubGlobal('fetch', fetcher);
});
afterEach(() => { cleanup(); client.clear(); vi.unstubAllGlobals(); vi.useRealTimers(); });

it('selectingServiceSetsActiveStateAndEnablesProgressionToDateTimeStep', async () => {
  render(view());
  const first = await screen.findByRole('radio', { name: /Consultation/ });
  const other = screen.getByRole('radio', { name: /Follow up/ });
  expect(screen.getByRole('heading', { name: profile.name })).toBeVisible();
  expect(first).toHaveAccessibleName(/1 hour 30 min.*\$56.50 CAD/);
  expect(first).not.toBeChecked(); expect(other).not.toBeChecked();
  expect(next()).toBeDisabled();
  fireEvent.click(first);
  expect(first).toBeChecked(); expect(other).not.toBeChecked(); expect(next()).toBeEnabled();
  expect(requestPaths().some(path => path.includes('/availability'))).toBe(false);
  fireEvent.click(next());
  expect(await seventh()).toBeEnabled();
  expect(screen.getByRole('heading', { name: 'Choose a Date & Time' })).toHaveFocus();
  expect(requestPaths()).toContain('/api/v1/public/b/cedar/services/one/availability?startDate=2027-11-06&endDate=2027-11-30');
  expect(screen.getByRole('button', { name: /November 1, 2027, Past/ })).toBeDisabled();
  expect(screen.getByRole('button', { name: /November 6, 2027, Unavailable/ })).toBeDisabled();
  expect(review()).toBeDisabled();
});

it('preserves distinct repeated-hour UTC intervals, revalidates on return and clears dependent choices', async () => {
  render(view()); await enter(); fireEvent.click(await seventh());
  const first = screen.getByRole('radio', { name: /01:00 AM GMT-4/ });
  const second = screen.getByRole('radio', { name: /01:00 AM GMT-5/ });
  fireEvent.click(first);
  expect(first).toBeChecked(); expect(first).toHaveAttribute('value', slotKey(fold[0]));
  fireEvent.click(second); expect(first).not.toBeChecked(); expect(second).toHaveAttribute('value', slotKey(fold[1]));
  fireEvent.click(review());
  expect(await screen.findByRole('heading', { name: 'Your Information' })).toHaveFocus();
  fireEvent.click(screen.getByRole('button', { name: 'Back to Date & Time' }));
  expect(screen.getByRole('heading', { name: 'Choose a Date & Time' })).toHaveFocus();
  expect(await screen.findByRole('radio', { name: /01:00 AM GMT-5/ })).toBeChecked();
  await waitFor(() => expect(review()).toBeEnabled());
  fireEvent.click(review());
  fireEvent.change(document.querySelector('#customer-full-name')!, { target: { value: 'Guest Example' } });
  fireEvent.change(document.querySelector('#customer-phone')!, { target: { value: '+1 555 0100' } });
  fireEvent.change(screen.getByRole('combobox', { name: 'Country or region for phone number' }), { target: { value: 'US' } });
  fireEvent.click(screen.getByRole('button', { name: /Continue to Review/ }));
  expect(await screen.findByRole('heading', { name: 'Review your booking' })).toHaveFocus();
  expect(screen.getByText('Guest Example')).toBeVisible();
  fireEvent.click(screen.getByRole('button', { name: 'Edit customer information' }));
  expect(document.querySelector('#customer-full-name')).toHaveValue('Guest Example');
  fireEvent.click(screen.getByRole('button', { name: 'Back to Date & Time' }));
  expect(await screen.findByRole('radio', { name: /01:00 AM GMT-5/ })).toBeChecked();
  fireEvent.click(screen.getByRole('button', { name: /November 8, 2027/ }));
  expect(review()).toBeDisabled();
  fireEvent.click(screen.getByRole('radio', { name: /08:00 AM/ }));
  fireEvent.click(screen.getByRole('button', { name: 'Change service' }));
  fireEvent.click(screen.getByRole('radio', { name: /Follow up/ }));
  fireEvent.click(next()); await seventh(); expect(review()).toBeDisabled();
  expect(requestPaths().at(-1)).toContain('/two/availability');
});

it('clears a removed slot on refetch, then a removed service on catalog refresh', async () => {
  render(view()); await enter(); fireEvent.click(await seventh());
  fireEvent.click(screen.getByRole('radio', { name: /01:00 AM GMT-5/ }));
  result = { ...month, days: [{ date: '2027-11-07', slots: [fold[0]] }] };
  await act(() => client.invalidateQueries({ queryKey: ['public-booking', 'cedar', 'availability'] }));
  expect(await screen.findByText(/selected time is no longer available/)).toBeVisible();
  expect(review()).toBeDisabled(); expect(screen.getByRole('radio')).not.toBeChecked();
  catalog = [services[1]];
  await act(() => client.invalidateQueries({ queryKey: catalogQuery('cedar').queryKey }));
  expect(await screen.findByText(/service is no longer available/)).toBeVisible(); expect(next()).toBeDisabled();
});

it('keeps new months isolated when a superseded request finishes late', async () => {
  let finish!: (r: Response) => void;
  render(view()); await enter(); await seventh();
  fetcher.mockImplementationOnce(() => new Promise(r => { finish = r; }));
  fireEvent.click(screen.getByRole('button', { name: 'Next month' }));
  expect(screen.getByRole('button', { name: /December 1, 2027, Loading/ })).toBeDisabled();
  expect(requestPaths().at(-1)).toContain('startDate=2027-12-01&endDate=2027-12-31');
  fireEvent.click(screen.getByRole('button', { name: 'Previous month' }));
  await seventh(); await act(async () => finish(respond({ ...month, days: [] })));
  expect(await seventh()).toBeEnabled();
});

it('distinguishes failed services, retry, and successful empty catalog', async () => {
  fetcher.mockResolvedValueOnce(respond(profile)).mockResolvedValueOnce(respond({}, 503)).mockResolvedValueOnce(respond({}, 503));
  catalog = []; render(view());
  expect(await screen.findByText('Unable to load services.')).toBeVisible();
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
  expect(await screen.findByText(/No services are currently available/)).toBeVisible(); expect(next()).toBeDisabled();
});

it('handles an unavailable business and resets choices between slugs', async () => {
  const app = render(view()); await enter(); await seventh();
  app.rerender(view('other'));
  expect(await screen.findByRole('radio', { name: /Consultation/ })).not.toBeChecked();
  expect(next()).toBeDisabled();
  fetcher.mockResolvedValueOnce(respond({}, 404));
  app.rerender(view('missing'));
  expect(await screen.findByRole('heading', { name: 'Booking page unavailable' })).toBeVisible();
  expect(requestPaths().filter(p => p.endsWith('/missing'))).toHaveLength(1);
});

it('rechecks an inactive service and recovers on the service step', async () => {
  render(view());
  fireEvent.click(await screen.findByRole('radio', { name: /Consultation/ }));
  catalog = [services[1]];
  fetcher.mockResolvedValueOnce(respond({ errors: { serviceId: ['Inactive service'] } }, 400));
  fireEvent.click(next());
  expect(await screen.findByText(/service is no longer available/)).toBeVisible();
  expect(next()).toBeDisabled(); expect(requestPaths().filter(path => path.includes('availability'))).toHaveLength(1);
});

it('keeps generic range errors separate from inactive services and an empty month', async () => {
  render(view()); fireEvent.click(await screen.findByRole('radio', { name: /Consultation/ }));
  fetcher.mockResolvedValueOnce(respond({ errors: { startDate: ['Invalid date'] } }, 400));
  fireEvent.click(next()); expect(await screen.findByText('Unable to load availability.')).toBeVisible();
  expect(review()).toBeDisabled();
  result = { ...month, days: [] };
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
  expect(await screen.findByText(/No times are available this month/)).toBeVisible();
});

it('fails closed on an invalid timezone and avoids requesting a fabricated range', async () => {
  fetcher.mockResolvedValueOnce(respond({ ...profile, timeZoneId: 'Bad/Zone' }));
  render(view()); await enter();
  expect(await screen.findByText(/timezone could not be verified/)).toBeVisible();
  expect(requestPaths().some(path => path.includes('availability'))).toBe(false); expect(review()).toBeDisabled();
});

it('rechecks the profile after an availability 404 and blocks stale selections', async () => {
  render(view()); fireEvent.click(await screen.findByRole('radio', { name: /Consultation/ }));
  fetcher.mockResolvedValue(respond({}, 404)); fireEvent.click(next());
  await waitFor(() => expect(screen.getByRole('heading', { name: 'Booking page unavailable' })).toBeVisible());
  expect(requestPaths().filter(p => p.endsWith('/cedar')).length).toBe(2);
});

it('preserves decimal cents and quoted text in service names before numeric decoding', async () => {
  const quotedName = 'Consultation with "price":123';
  const body = JSON.stringify([{ ...services[0], name: quotedName, price: 'AMOUNT' }])
    .replace('"AMOUNT"', '9999999999999999.99');
  fetcher.mockResolvedValueOnce(respond(profile)).mockResolvedValueOnce(new Response(body, {
    headers: { 'content-type': 'application/json' },
  }));
  render(view());
  expect(await screen.findByRole('radio')).toHaveAccessibleName(/"price":123.*9,999,999,999,999,999\.99 CAD/);
});

it('uses initials when an external business logo fails to load', async () => {
  fetcher.mockResolvedValueOnce(respond({ ...profile, logoUrl: 'https://example.org/brand.png' }));
  render(view());
  await screen.findByRole('radio', { name: /Consultation/ });
  const logo = screen.getByRole('banner').querySelector('img')!;
  expect(logo).toHaveAttribute('referrerpolicy', 'no-referrer');
  fireEvent.error(logo);
  expect(screen.getByRole('banner')).toHaveTextContent('CS');
});

it('moves the range past business-local midnight when returning to an open page', async () => {
  render(view()); await enter(); fireEvent.click(await seventh());
  fireEvent.click(screen.getByRole('radio', { name: /01:00 AM GMT-5/ }));
  vi.setSystemTime(new Date('2027-11-08T15:00:00Z'));
  fireEvent.focus(window);
  expect(await screen.findByText(/selected time is no longer available/)).toBeVisible();
  expect(requestPaths().at(-1)).toContain('startDate=2027-11-08');
  expect(review()).toBeDisabled();
});

async function reachReview() {
  render(view()); await enter(); fireEvent.click(await seventh());
  fireEvent.click(screen.getByRole('radio', { name: /01:00 AM GMT-5/ })); fireEvent.click(review());
  fireEvent.change(document.querySelector('#customer-full-name')!, { target: { value: 'Guest Example' } });
  fireEvent.change(document.querySelector('#customer-phone')!, { target: { value: '+1 555 0100' } });
  fireEvent.change(screen.getByRole('combobox', { name: /Country or region/ }), { target: { value: 'US' } });
  fireEvent.change(document.querySelector('#customer-email')!, { target: { value: 'guest@example.com' } });
  fireEvent.click(screen.getByRole('button', { name: /Continue to Review/ }));
  await screen.findByRole('heading', { name: 'Review your booking' }); document.cookie = 'XSRF-TOKEN=test-token; path=/';
}
const confirmBooking = () => screen.getByRole('button', { name: 'Confirm Booking' });
const posts = () => fetcher.mock.calls.filter(([url, init]) => String(url).endsWith('/bookings') && init?.method === 'POST');

it('submits one exact snapshot, locks controls, and receives the authoritative receipt', async () => {
  await reachReview(); let resolve!: (value: Response) => void; const original = fetcher.getMockImplementation()!;
  fetcher.mockImplementation((url, init) => String(url).endsWith('/bookings') ? new Promise<Response>(r => { resolve = r; }) : original(url, init));
  fireEvent.click(confirmBooking()); fireEvent.click(confirmBooking()); await waitFor(() => expect(posts()).toHaveLength(1));
  expect(screen.getByText('Submitting your booking…')).toBeVisible(); expect(confirmBooking()).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Edit service' })).toBeDisabled();
  const [, options] = posts()[0]; expect(JSON.parse(String(options?.body))).toEqual({ serviceId: 'one', startTimeUtc: fold[1].startTimeUtc, customerName: 'Guest Example', customerPhone: '+1 555 0100', customerPhoneRegion: 'US', customerEmail: 'guest@example.com' });
  expect(new Headers(options?.headers).get('X-XSRF-TOKEN')).toBe('test-token');
  await act(async () => resolve(respond({ referenceCode: 'ABC12', status: 'Pending', startTimeUtc: fold[1].startTimeUtc, endTimeUtc: fold[1].endTimeUtc, serviceNameSnapshot: 'Server name', servicePriceSnapshot: 56.5 }, 201)));
  expect(await screen.findByText('ABC12')).toBeVisible();
  expect(screen.getByText('Server name')).toBeVisible();
  expect(screen.getByText('$56.50 CAD')).toBeVisible();
  expect(screen.queryByRole('button')).not.toBeInTheDocument(); expect(posts()).toHaveLength(1);
});

it('recovers from a conflict and preserves customer details', async () => {
  await reachReview(); const original = fetcher.getMockImplementation()!;
  fetcher.mockImplementation((url, init) => String(url).endsWith('/bookings') ? Promise.resolve(respond({}, 409)) : original(url, init));
  const before = requestPaths().filter(path => path.includes('/availability?')).length;
  fireEvent.click(confirmBooking()); expect(await screen.findByText(/time is no longer available/i)).toBeVisible();
  expect(screen.getByRole('heading', { name: 'Choose a Date & Time' })).toBeVisible();
  await waitFor(() => expect(requestPaths().filter(path => path.includes('/availability?')).length).toBeGreaterThan(before)); expect(review()).toBeDisabled();
  await waitFor(() => expect(screen.getByRole('radio', { name: /01:00 AM GMT-4/ })).toBeEnabled());
  fireEvent.click(screen.getByRole('radio', { name: /01:00 AM GMT-4/ })); fireEvent.click(review());
  expect(document.querySelector('#customer-full-name')).toHaveValue('Guest Example');
});

it.each([
  [400, { errors: { customerPhone: ['Check your phone number.'] } }, /Check your phone number/],
  [429, {}, /Too many requests/], [500, {}, /could not confirm whether your booking/],
])('handles HTTP %s without reporting success', async (status, body, message) => {
  await reachReview(); const original = fetcher.getMockImplementation()!;
  fetcher.mockImplementation((url, init) => String(url).endsWith('/bookings') ? Promise.resolve(respond(body, status)) : original(url, init));
  fireEvent.click(confirmBooking()); expect(await screen.findByText(message)).toBeVisible(); expect(screen.queryByText(/Reference:/)).not.toBeInTheDocument();
  if (status === 400) expect(document.querySelector('#customer-phone')).toHaveValue('+1 555 0100');
  if (status === 500) { expect(confirmBooking()).toBeDisabled(); fireEvent.click(confirmBooking()); expect(posts()).toHaveLength(1); }
});

it('treats a lost response as uncertain and prevents another submission', async () => {
  await reachReview(); const original = fetcher.getMockImplementation()!;
  fetcher.mockImplementation((url, init) => String(url).endsWith('/bookings') ? Promise.reject(new TypeError('network')) : original(url, init));
  fireEvent.click(confirmBooking()); expect(await screen.findByText(/could not confirm whether your booking/)).toBeVisible();
  expect(confirmBooking()).toBeDisabled(); fireEvent.click(confirmBooking()); expect(posts()).toHaveLength(1);
});

it('does not submit an expired selected slot', async () => {
  await reachReview(); vi.setSystemTime(new Date('2027-11-07T08:00:00Z'));
  fireEvent.click(confirmBooking()); expect(screen.getByText(/details need to be checked/)).toBeVisible(); expect(posts()).toHaveLength(0);
});

it('refreshes resources after a 404 instead of leaving the review available', async () => {
  await reachReview(); const original = fetcher.getMockImplementation()!;
  fetcher.mockImplementation((url, init) => String(url).endsWith('/bookings') ? Promise.resolve(respond({}, 404)) : original(url, init));
  fireEvent.click(confirmBooking()); expect(await screen.findByText(/service is no longer available/)).toBeVisible();
  expect(screen.queryByRole('button', { name: 'Confirm Booking' })).not.toBeInTheDocument();
  await screen.findByRole('heading', { name: 'Choose a Service' });
});

it('refreshes the catalog when a service becomes inactive', async () => {
  await reachReview(); const original = fetcher.getMockImplementation()!;
  fetcher.mockImplementation((url, init) => String(url).endsWith('/bookings') ? Promise.resolve(respond({ errors: { serviceId: ['Service is inactive.'] } }, 400)) : original(url, init));
  const before = requestPaths().filter(path => path.endsWith('/services')).length;
  fireEvent.click(confirmBooking()); expect(await screen.findByText('Service is inactive.')).toBeVisible();
  await waitFor(() => expect(requestPaths().filter(path => path.endsWith('/services')).length).toBeGreaterThan(before));
  expect(screen.queryByRole('button', { name: 'Confirm Booking' })).not.toBeInTheDocument();
});
