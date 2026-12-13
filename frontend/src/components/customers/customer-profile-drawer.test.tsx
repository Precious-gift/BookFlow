import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { CustomerProfileDrawer } from './customer-profile-drawer';
import { CustomerDirectory } from './customer-directory';
import { customerDetailsKey, customerDirectoryKey, type CustomerDossier } from '@/lib/customers';

const original: CustomerDossier = { id: 'jane', name: 'Jane Doe', normalizedPhone: '+14155550192', isPhoneValid: true, email: 'jane@example.com', notes: 'Morning appointments', appointmentHistory: [
  { id: 'b', startTimeUtc: '2026-12-12T23:30:00Z', status: 'Pending', serviceNameSnapshot: 'Historical pending', servicePriceSnapshot: '20.00' },
  { id: 'a', startTimeUtc: '2026-12-11T10:00:00Z', status: 'Completed', serviceNameSnapshot: 'Original haircut', servicePriceSnapshot: '45.50' },
  { id: 'c', startTimeUtc: '2026-12-11T10:00:00Z', status: 'Cancelled', serviceNameSnapshot: 'Old cancelled service', servicePriceSnapshot: '10.00' },
  { id: 'd', startTimeUtc: '2026-12-10T10:00:00Z', status: 'Confirmed', serviceNameSnapshot: 'Historical confirmed', servicePriceSnapshot: '30.00' },
] };
let stored: CustomerDossier;
let fetchMock: ReturnType<typeof vi.fn>;
let putHandler: ((body: Record<string, unknown>) => Response | Promise<Response>) | undefined;
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const puts = () => fetchMock.mock.calls.filter(([, options]) => options?.method === 'PUT');
const payload = () => JSON.parse(puts().at(-1)![1].body);
function mount(directory = false) {
  const cache = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: Infinity }, mutations: { retry: false } } });
  const onClose = vi.fn();
  const view = render(<QueryClientProvider client={cache}>{directory ? <CustomerDirectory tenant="tenant" /> : <CustomerProfileDrawer id="jane" tenant="tenant" onClose={onClose} />}</QueryClientProvider>);
  return { ...view, cache, onClose };
}
const ready = () => screen.findByRole('textbox', { name: 'Private notes' });
const changeNotes = (value: string) => fireEvent.change(screen.getByLabelText('Private notes'), { target: { value } });
const edit = () => fireEvent.click(screen.getByRole('button', { name: 'Edit contact' }));
const saveContact = () => fireEvent.click(screen.getByRole('button', { name: 'Save contact' }));
describe('T-44 customer dossier', () => {
  beforeEach(() => {
    stored = structuredClone(original); putHandler = undefined;
    document.cookie = 'XSRF-TOKEN=t44-csrf; path=/';
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); this.querySelector<HTMLElement>('button, input')?.focus(); };
    HTMLDialogElement.prototype.close = function () { this.removeAttribute('open'); };
    vi.spyOn(window, 'confirm').mockReturnValue(false);
    fetchMock = vi.fn(async (path: string, options?: RequestInit) => {
      if (path === '/api/v1/auth/csrf') return json({});
      if (path === '/api/v1/business-profile') return json({ timeZoneId: 'Africa/Lagos', currencyCode: 'USD', currencySymbol: '$' });
      if (options?.method === 'PUT') {
        const body = JSON.parse(options.body as string);
        if (putHandler) return putHandler(body);
        stored = { ...stored, name: body.name, normalizedPhone: body.phone, email: body.email, notes: body.notes };
        return json(stored);
      }
      if (path.startsWith('/api/v1/customers?')) return json({ items: [stored], totalCount: 1, page: 1, pageSize: 50 });
      return json(stored);
    });
    vi.stubGlobal('fetch', fetchMock);
  });
  afterEach(() => { vi.unstubAllGlobals(); vi.restoreAllMocks(); document.cookie = 'XSRF-TOKEN=; max-age=0; path=/'; });

  it.each([0, 1])('opens actual dossier from directory row/card %i', async index => {
    mount(true);
    const triggers = await screen.findAllByRole('button', { name: 'Open customer profile for Jane Doe' });
    triggers[index].focus(); fireEvent.click(triggers[index]); await ready();
    expect(screen.getByRole('dialog', { name: 'Jane Doe' })).toBeInTheDocument();
    fireEvent.click(screen.getByLabelText('Close customer profile'));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument(); expect(triggers[index]).toHaveFocus();
  });
  it('renders authoritative contact, validity, Completed visits and all ordered historical snapshots in business time/currency', async () => {
    mount(); await ready();
    expect(screen.getByText('jane@example.com')).toBeInTheDocument(); expect(screen.getByText('Valid phone format')).toBeInTheDocument();
    expect(screen.getByRole('region', { name: 'Customer summary' })).toHaveTextContent('Total visits1Completed appointments only.');
    const history = screen.getByRole('region', { name: 'Appointment history (4)' });
    const items = within(history).getAllByRole('listitem');
    expect(items.map(item => item.textContent)).toEqual([expect.stringContaining('Historical pending'), expect.stringContaining('Original haircut'), expect.stringContaining('Old cancelled service'), expect.stringContaining('Historical confirmed')]);
    expect(items[0]).toHaveTextContent('Dec 13, 2026, 12:30 AM'); expect(items[1]).toHaveTextContent('$45.50');
    for (const status of ['Pending', 'Completed', 'Cancelled', 'Confirmed']) expect(within(history).getByText(status)).toBeInTheDocument();
  });
  it('shows raw invalid phone, missing email and empty history', async () => {
    stored = { ...stored, normalizedPhone: 'RAW-invalid', isPhoneValid: false, email: null, appointmentHistory: [] };
    mount(); await ready(); expect(screen.getByText('RAW-invalid')).toBeInTheDocument(); expect(screen.getByText('Invalid phone format')).toBeInTheDocument();
    expect(screen.getByText('No email provided')).toBeInTheDocument(); expect(await screen.findByText('No appointment history yet.')).toBeInTheDocument();
  });
  it('shows loading skeleton, error and successful retry', async () => {
    fetchMock.mockImplementationOnce(async () => json({ title: 'Unavailable' }, 500));
    mount(); expect(screen.getByText('Loading customer profile…')).toHaveAttribute('aria-busy', 'true');
    expect(await screen.findByText('Unable to load customer profile.')).toBeInTheDocument(); fireEvent.click(screen.getByText('Try again')); await ready();
  });
  it('populates notes, counts characters, clamps 2000 and requires dirty explicit save', async () => {
    mount(); const notes = await ready(); expect(notes).toHaveValue(original.notes); expect(screen.getByText('20 / 2000')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save notes' })).toBeDisabled(); changeNotes('a'.repeat(2001)); expect(notes).toHaveValue('a'.repeat(2000)); expect(notes).toHaveAttribute('maxlength', '2000');
    expect(screen.getByText('2000 / 2000 · Unsaved changes')).toBeInTheDocument(); expect(puts()).toHaveLength(0);
  });
  it('MANDATORY: edits existing notes and PUTs updated notes, preserved contact and CSRF header to the correct endpoint', async () => {
    const { cache } = mount(); await ready(); const invalidation = vi.spyOn(cache, 'invalidateQueries');
    changeNotes('Prefers afternoons'); fireEvent.click(screen.getByRole('button', { name: 'Save notes' })); await screen.findByText('Notes saved.');
    expect(puts()).toHaveLength(1); expect(puts()[0][0]).toBe('/api/v1/customers/jane');
    expect(payload()).toEqual({ name: original.name, phone: original.normalizedPhone, email: original.email, notes: 'Prefers afternoons' });
    expect(new Headers(puts()[0][1].headers).get('X-XSRF-TOKEN')).toBe('t44-csrf');
    expect(cache.getQueryData(customerDetailsKey('tenant', 'jane'))).toEqual({ ...original, notes: 'Prefers afternoons' });
    expect(invalidation).toHaveBeenCalledWith({ queryKey: ['/api/v1/customers', 'tenant'] }); expect(screen.getByRole('button', { name: 'Save notes' })).toBeDisabled();
  });
  it('preserves unchanged fallback phone identity with selected region, and clears optional email while retaining notes', async () => {
    stored = { ...stored, normalizedPhone: '02079460000', isPhoneValid: false };
    mount(); await ready(); edit(); fireEvent.change(screen.getByLabelText(/Country or region/), { target: { value: 'GB' } });
    fireEvent.change(screen.getByRole('textbox', { name: /Full Name/ }), { target: { value: 'Updated Jane' } });
    fireEvent.change(screen.getByLabelText('Email'), { target: { value: '' } }); saveContact(); await screen.findByText('Contact information saved.');
    expect(payload()).toEqual({ name: 'Updated Jane', phone: '02079460000', email: null, notes: original.notes });
  });
  it.each(['', 'GB'])('changed phone sends explicit region only when provided (%s)', async region => {
    mount(); await ready(); edit(); expect(screen.getByLabelText(/Country or region/)).toHaveValue('');
    fireEvent.change(screen.getByRole('textbox', { name: /Phone Number/ }), { target: { value: '020 7946 0000' } });
    if (region) fireEvent.change(screen.getByLabelText(/Country or region/), { target: { value: region } });
    saveContact(); await screen.findByText('Contact information saved.');
    expect(payload()).toEqual({ name: original.name, phone: '020 7946 0000', email: original.email, notes: original.notes, ...(region ? { phoneRegion: region } : {}) });
  });
  it('retains contact inputs on 409 and recovers with a corrected phone', async () => {
    putHandler = () => json({ title: 'Conflict' }, 409);
    mount(); await ready(); edit(); fireEvent.change(screen.getByRole('textbox', { name: /Phone Number/ }), { target: { value: '+14155550193' } }); saveContact();
    expect(await screen.findByRole('alert')).toHaveTextContent('already belongs to another customer'); expect(screen.getByRole('textbox', { name: /Phone Number/ })).toHaveValue('+14155550193'); expect(puts()).toHaveLength(1);
    putHandler = undefined; fireEvent.change(screen.getByRole('textbox', { name: /Phone Number/ }), { target: { value: '+14155550194' } }); saveContact(); await screen.findByText('Contact information saved.'); expect(puts()).toHaveLength(2);
  });
  it('prevents duplicate and overlapping saves while a notes update is pending', async () => {
    let finish!: (response: Response) => void; putHandler = () => new Promise(resolve => { finish = resolve; });
    mount(); await ready(); changeNotes('Saved once'); const save = screen.getByRole('button', { name: 'Save notes' }); fireEvent.click(save); fireEvent.click(save);
    await waitFor(() => expect(puts()).toHaveLength(1)); expect(screen.getByRole('button', { name: 'Edit contact' })).toBeDisabled(); expect(screen.getByLabelText('Close customer profile')).toBeDisabled();
    await act(async () => finish(json({ ...stored, notes: 'Saved once' }))); await screen.findByText('Notes saved.');
  });
  it('keeps a dirty notes draft during contact save and uses stored notes, then latest contact for notes save', async () => {
    mount(); await ready(); changeNotes('Unsaved private draft'); edit(); fireEvent.change(screen.getByRole('textbox', { name: /Full Name/ }), { target: { value: 'New name' } }); saveContact();
    await screen.findByText('Contact information saved.'); expect(payload().notes).toBe(original.notes); expect(screen.getByLabelText('Private notes')).toHaveValue('Unsaved private draft');
    fireEvent.click(screen.getByRole('button', { name: 'Save notes' })); await screen.findByText('Notes saved.'); expect(payload().name).toBe('New name'); expect(payload().notes).toBe('Unsaved private draft');
  });
  it('keeps dirty notes on refetch and builds replacement from latest authoritative contact', async () => {
    const { cache } = mount(); await ready(); changeNotes('My draft');
    stored = { ...stored, name: 'Server changed', email: 'new@example.com', notes: 'External notes' };
    fireEvent.click(screen.getByText('Refresh customer')); await waitFor(() => expect(screen.getByRole('dialog')).toHaveAccessibleName('Server changed'));
    expect(screen.getByLabelText('Private notes')).toHaveValue('My draft'); expect(screen.getByText(/Stored notes have changed/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Save notes' })); await screen.findByText('Notes saved.'); expect(payload()).toMatchObject({ name: 'Server changed', email: 'new@example.com', notes: 'My draft' });
    expect(cache.getQueryData(customerDetailsKey('other-tenant', 'jane'))).toBeUndefined();
  });
  it('protects notes from dismissal, switching customers and page unload', async () => {
    mount(true); const triggers = await screen.findAllByRole('button', { name: /Open customer profile/ }); fireEvent.click(triggers[0]); await ready(); changeNotes('Unsaved');
    fireEvent.click(screen.getByLabelText('Close customer profile')); expect(window.confirm).toHaveBeenCalledWith('Discard unsaved notes?'); expect(screen.getByRole('dialog')).toBeInTheDocument();
    fireEvent.click(triggers[1]); expect(screen.getByLabelText('Private notes')).toHaveValue('Unsaved');
    const event = new Event('beforeunload', { cancelable: true }); window.dispatchEvent(event); expect(event.defaultPrevented).toBe(true);
    vi.mocked(window.confirm).mockReturnValue(true); fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true })); expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
  it('protects dirty contact dismissal and retains drafts after field validation', async () => {
    mount(); await ready(); edit(); fireEvent.change(screen.getByLabelText('Email'), { target: { value: 'bad' } }); saveContact(); expect(screen.getByText('Enter a valid email address.')).toBeInTheDocument(); expect(puts()).toHaveLength(0);
    fireEvent.click(screen.getByText('Cancel')); expect(window.confirm).toHaveBeenCalledWith('Discard unsaved contact changes?'); expect(screen.getByLabelText('Email')).toHaveValue('bad');
  });
  it.each([400, 401, 403, 500])('retains drafts and handles HTTP %i without retries', async status => {
    putHandler = () => json({ title: 'Rejected', errors: status === 400 ? { name: ['Name rejected by server.'] } : undefined }, status);
    mount(); await ready(); changeNotes('Keep this'); fireEvent.click(screen.getByRole('button', { name: 'Save notes' })); await screen.findByRole('alert');
    expect(screen.getByLabelText('Private notes')).toHaveValue('Keep this'); expect(puts()).toHaveLength(1);
    if (status !== 400) expect(screen.getByRole('button', { name: 'Save notes' })).toBeDisabled();
  });
  it('synchronizes directory after contact response', async () => {
    const { cache } = mount(true); const trigger = (await screen.findAllByRole('button', { name: /Open customer profile/ }))[0]; fireEvent.click(trigger); await ready(); edit();
    fireEvent.change(screen.getByRole('textbox', { name: /Full Name/ }), { target: { value: 'Directory sync' } }); saveContact(); await screen.findByText('Contact information saved.');
    await waitFor(() => expect(cache.getQueryData<{ items: CustomerDossier[] }>(customerDirectoryKey('tenant', '', 1, 50))?.items[0].name).toBe('Directory sync'));
  });
});
