import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AvailabilityClient } from './availability-client';
import { availabilityKey, type AvailabilityResponse, type AvailabilityUpdate } from '@/lib/availability';
import { currentUserQueryKey, clearAuthenticatedClientState } from '@/lib/auth';
import { businessProfileQueryKey } from '@/lib/business-profile';
import * as csrf from '@/lib/csrf';

const A = '"0x000000000000000A"', B = '"0x000000000000000B"';
const key = availabilityKey('owner');
const empty = { workingPeriods: [], unavailablePeriods: [] };
const savedShift = { id: 'persisted', dayOfWeek: 1, startTime: '09:00:00.0000001', endTime: '17:00:00', endsAtMidnight: false };
const scheduleB = { ...empty, workingPeriods: [savedShift] };
const response = (data: unknown, tag: string | null = A, status = 200) => new Response(JSON.stringify(data), {
  status, headers: { 'content-type': 'application/json', ...(tag && { etag: tag }) },
});
let cache: QueryClient;
let request: ReturnType<typeof vi.fn<typeof fetch>>;
const puts = () => request.mock.calls.filter(([, init]) => init?.method === 'PUT').map(([, init]) => ({
  headers: new Headers(init!.headers), body: JSON.parse(init!.body as string) as AvailabilityUpdate, credentials: init!.credentials,
}));
const toggle = (name: string) => fireEvent.click(screen.getByRole('switch', { name }));
const click = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }));
const save = () => click('Save Changes');
const input = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });

function mount() {
  render(<QueryClientProvider client={cache}><AvailabilityClient /></QueryClientProvider>);
}
async function load(data: AvailabilityResponse = empty) {
  request.mockResolvedValueOnce(response(data));
  mount();
  await screen.findByRole('switch', { name: 'Monday' });
}
beforeEach(() => {
  // jsdom has the dialog element but does not implement the browser's top layer.
  HTMLDialogElement.prototype.showModal = function () { this.open = true; };
  HTMLDialogElement.prototype.close = function () { this.open = false; };
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(new Date('2030-01-01T00:00:00Z'));
  cache = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity }, mutations: { retry: false } } });
  cache.setQueryData(currentUserQueryKey, { id: 'owner', role: 'Owner', businessId: 'tenant' });
  cache.setQueryData(businessProfileQueryKey, { timeZoneId: 'Africa/Lagos' });
  request = vi.fn<typeof fetch>();
  vi.stubGlobal('fetch', request);
  vi.spyOn(csrf, 'bootstrapCsrf').mockResolvedValue(true);
  vi.spyOn(window, 'confirm').mockReturnValue(true);
  document.cookie = 'XSRF-TOKEN=fixture; path=/';
});
afterEach(() => { cleanup(); cache.clear(); vi.restoreAllMocks(); vi.unstubAllGlobals(); vi.useRealTimers(); });

describe('owner availability editor', () => {
  it('configuresNonOverlappingSplitShiftsAndSubmitsValidAggregateWithETag', async () => {
    await load();
    expect(screen.getAllByRole('switch')).toHaveLength(7);
    toggle('Monday');
    input('Monday shift 1 Closes', '12:00');
    click('Add Monday shift');
    input('Monday shift 2 Opens', '13:00'); input('Monday shift 2 Closes', '17:00');
    request.mockResolvedValueOnce(response(scheduleB, B));
    save();
    await screen.findByText('Availability settings saved successfully.');
    expect(puts()).toHaveLength(1);
    expect(puts()[0].body).toEqual({ workingPeriods: [
      { dayOfWeek: 1, startTime: '09:00:00', endTime: '12:00:00', endsAtMidnight: false },
      { dayOfWeek: 1, startTime: '13:00:00', endTime: '17:00:00', endsAtMidnight: false },
    ], unavailablePeriods: [] });
    expect(puts()[0].headers.get('If-Match')).toBe(A);
    expect(puts()[0].headers.get('X-XSRF-TOKEN')).toBe('fixture');
    expect(puts()[0].credentials).toBe('same-origin');
    expect(screen.getByRole('button', { name: 'Save Changes' })).toBeDisabled();
    toggle('Sunday'); request.mockResolvedValueOnce(response(scheduleB, B)); save();
    await waitFor(() => expect(puts()).toHaveLength(2));
    expect(puts()[1].headers.get('If-Match')).toBe(B);
    expect(puts()[1].body.workingPeriods[0]).toEqual(savedShift);
    expect(puts()[1].body.workingPeriods[1].dayOfWeek).toBe(0);
  });

  it('backgroundRefetchDoesNotReplaceDirtyDraftBaseETag', async () => {
    await load(); toggle('Tuesday');
    request.mockResolvedValueOnce(response(scheduleB, B));
    await act(() => cache.refetchQueries({ queryKey: key }));
    await screen.findByText(/a newer schedule is available/i);
    expect(screen.getByRole('switch', { name: 'Monday' })).not.toBeChecked();
    request.mockResolvedValueOnce(response(scheduleB, B)); save();
    await waitFor(() => expect(puts()[0].headers.get('If-Match')).toBe(A));
    expect(puts()[0].body.workingPeriods[0].dayOfWeek).toBe(2);
  });

  it('requires explicit successful reload after 412 and preserves the draft on cancel and failed reload', async () => {
    await load(); toggle('Friday'); request.mockResolvedValueOnce(response({}, null, 412)); save();
    const reload = await screen.findByRole('button', { name: 'Reload Latest Schedule' });
    expect(puts()).toHaveLength(1);
    expect(cache.getQueryData(key)).toEqual({ data: empty, etag: A });
    expect(screen.queryByText(/saved successfully/i)).toBeNull();
    vi.mocked(window.confirm).mockReturnValueOnce(false); fireEvent.click(reload);
    expect(request).toHaveBeenCalledTimes(2);
    request.mockRejectedValueOnce(new TypeError('offline')); fireEvent.click(reload);
    await screen.findByText(/Reload failed/);
    expect(screen.getByRole('switch', { name: 'Friday' })).toBeChecked();
    expect(screen.getByRole('button', { name: 'Save Changes' })).toBeDisabled();
    request.mockResolvedValueOnce(response(scheduleB, B)); fireEvent.click(reload);
    await waitFor(() => expect(screen.getByRole('switch', { name: 'Monday' })).toBeChecked());
    expect(screen.getByRole('switch', { name: 'Friday' })).not.toBeChecked();
    toggle('Friday'); request.mockResolvedValueOnce(response(scheduleB, B)); save();
    await waitFor(() => expect(puts()[1].headers.get('If-Match')).toBe(B));
  });

  it('cancels an older in-flight GET and prevents duplicate PUTs', async () => {
    await load(); toggle('Monday');
    let finishGet!: (r: Response) => void, finishPut!: (r: Response) => void;
    request.mockImplementationOnce(() => new Promise(resolve => { finishGet = resolve; }));
    const fetching = cache.refetchQueries({ queryKey: key });
    request.mockImplementationOnce(() => new Promise(resolve => { finishPut = resolve; }));
    save(); await screen.findByText('Saving…'); click('Saving…');
    await waitFor(() => expect(puts()).toHaveLength(1));
    await act(async () => { finishPut(response(scheduleB, B)); });
    await screen.findByText(/saved successfully/);
    await act(async () => { finishGet(response(empty, A)); await fetching; });
    expect(cache.getQueryData(key)).toEqual({ data: scheduleB, etag: B });
    await act(() => clearAuthenticatedClientState(cache));
    expect(cache.getQueryData(key)).toBeUndefined();
  });

  it('blocks overlapping shifts and closes a day when its last shift is removed', async () => {
    await load(); toggle('Monday'); click('Add Monday shift');
    input('Monday shift 2 Opens', '10:00'); input('Monday shift 2 Closes', '12:00');
    expect(screen.getByText(/overlaps another/)).toBeVisible();
    expect(screen.getByRole('button', { name: 'Save Changes' })).toBeDisabled();
    click('Remove Monday shift 2'); click('Remove Monday shift 1');
    expect(screen.getByRole('switch', { name: 'Monday' })).not.toBeChecked();
    expect(puts()).toHaveLength(0);
  });

  it('keeps the draft retryable if the authenticated CSRF bootstrap fails before PUT', async () => {
    await load(); toggle('Monday');
    vi.mocked(csrf.bootstrapCsrf).mockResolvedValueOnce(false);
    save();
    await screen.findByText(/could not prepare a secure save/i);
    expect(puts()).toHaveLength(0);
    expect(screen.getByRole('button', { name: 'Save Changes' })).toBeEnabled();
  });

  it('serializes an exclusive full day and discards unsaved changes', async () => {
    await load(); toggle('Wednesday'); click('Discard');
    expect(screen.getByRole('switch', { name: 'Wednesday' })).not.toBeChecked();
    toggle('Wednesday'); input('Wednesday shift 1 Opens', '00:00');
    fireEvent.click(screen.getByLabelText('Wednesday shift 1 ends at midnight'));
    expect(screen.getByText(/Full day/)).toBeVisible();
    request.mockResolvedValueOnce(response(empty, B)); save();
    await waitFor(() => expect(puts()[0].body.workingPeriods[0]).toEqual({
      dayOfWeek: 3, startTime: '00:00:00', endTime: '00:00:00', endsAtMidnight: true,
    }));
  });

  it('adds, edits and removes a business-local future block and preserves protected records verbatim', async () => {
    const historical = [
      { id: 'old', startDateTime: '2029-12-31T00:00:00.0000001Z', endDateTime: '2029-12-31T01:00:00.9999999Z', reason: ' original ' },
      { id: 'active', startDateTime: '2029-12-31T20:00:00Z', endDateTime: '2030-01-01T01:00:00Z', reason: null },
    ];
    await load({ ...empty, unavailablePeriods: historical });
    expect(screen.getByText('Ongoing')).toBeVisible(); expect(screen.getByText('Completed')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
    const addBlock = screen.getByRole('button', { name: /Add blocked period/ });
    addBlock.focus(); fireEvent.click(addBlock);
    click('Cancel');
    expect(addBlock).toHaveFocus();
    click(/Add blocked period/);
    input('Start date and time', '2030-05-01T23:00'); input('End date and time', '2030-05-03T01:00');
    input('Reason (optional)', '  Travel  '); click('Add period');
    await screen.findByText('Travel');
    click('Edit'); input('Reason (optional)', '   '); click('Update period');
    request.mockResolvedValueOnce(response({ ...empty, unavailablePeriods: [...historical, { id: 'new', startDateTime: '2030-05-01T22:00:00.000Z', endDateTime: '2030-05-03T00:00:00.000Z', reason: null }] }, B)); save();
    await screen.findByText(/saved successfully/);
    expect(puts()[0].body.unavailablePeriods).toEqual([...historical, {
      startDateTime: '2030-05-01T22:00:00.000Z', endDateTime: '2030-05-03T00:00:00.000Z', reason: null,
    }]);
    click('Remove'); expect(screen.queryByText('Upcoming')).toBeNull();
  });

  it('refuses to edit an incomplete or unversioned GET and allows a deliberate retry', async () => {
    request.mockResolvedValueOnce(response(empty, null)); mount();
    await screen.findByText(/valid schedule version/); expect(screen.queryAllByRole('switch')).toHaveLength(0);
    request.mockResolvedValueOnce(response(empty)); click('Try again');
    await screen.findByRole('switch', { name: 'Monday' });
  });

  it.each([403, 404, 428, 500, 'offline', 'missing-etag'])('requires reconciliation and preserves values after %s', async error => {
    await load(); toggle('Saturday');
    if (error === 'offline') request.mockRejectedValueOnce(new TypeError('offline'));
    else request.mockResolvedValueOnce(response(empty, null, typeof error === 'number' ? error : 200));
    save(); await screen.findByRole('button', { name: 'Reload Latest Schedule' });
    expect(screen.getByRole('switch', { name: 'Saturday' })).toBeChecked();
    expect(screen.getByRole('button', { name: 'Save Changes' })).toBeDisabled();
    expect(puts()).toHaveLength(1);
  });
  it('maps indexed server errors to the submitted shift even when weekdays display in a different order', async () => {
    await load(); toggle('Sunday'); toggle('Monday');
    request.mockResolvedValueOnce(response({ errors: { 'workingPeriods[0].endTime': ['Check this end time.'] } }, null, 400));
    save(); await screen.findByText('Check this end time.');
    const field = screen.getByLabelText('Sunday shift 1 Closes');
    expect(within(field.closest('label')!.parentElement!.parentElement!).getByText('Check this end time.')).toBeVisible();
  });
});
