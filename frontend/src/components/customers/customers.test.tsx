import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import CustomersPage from '@/app/(owner)/portal/customers/page';
import { CustomerDirectory } from './customer-directory';
import { CustomerTable } from './customer-table';
import { CustomerCard } from './customer-card';
import { apiClient } from '@/lib/api-client';
import { customerDirectoryKey, type Customer, type CustomerPage } from '@/lib/customers';

vi.mock('@/lib/api-client', async importOriginal => ({ ...await importOriginal<typeof import('@/lib/api-client')>(), apiClient: vi.fn() }));
const api = vi.mocked(apiClient);
const jane: Customer = { id: 'jane', name: 'Jane Doe', normalizedPhone: '+15551234567', isPhoneValid: true, email: 'jane@example.com' };
const invalid: Customer = { id: 'invalid', name: 'Invalid contact', normalizedPhone: 'ORIGINAL-invalid', isPhoneValid: false, email: null };
const response = (overrides: Partial<CustomerPage> = {}): CustomerPage => ({ items: [jane, invalid], totalCount: 2, page: 1, pageSize: 50, ...overrides });
function setup(handler: (url: URL, signal?: AbortSignal | null) => unknown = () => response()) {
  api.mockImplementation((path, options) => Promise.resolve(path === '/api/v1/auth/me' ? { businessId: 'tenant', role: 'Owner' }
    : path === '/api/v1/customers/jane' ? { ...jane, notes: null, appointmentHistory: [] }
      : path === '/api/v1/business-profile' ? { timeZoneId: 'Africa/Lagos', currencyCode: 'NGN', currencySymbol: '₦' }
        : handler(new URL(path, 'http://localhost'), options?.signal)));
}
function mount(page = <CustomerDirectory tenant="tenant" />) {
  const cache = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: Infinity } } });
  return { ...render(<QueryClientProvider client={cache}>{page}</QueryClientProvider>), cache };
}
async function tick(ms = 0) {
  await act(async () => { await vi.advanceTimersByTimeAsync(ms); });
  await act(async () => { await vi.advanceTimersByTimeAsync(1); });
}
function search(value: string) { fireEvent.change(screen.getByRole('searchbox', { name: 'Search customers' }), { target: { value } }); }
const directoryRequests = () => api.mock.calls.filter(([url]) => url.startsWith('/api/v1/customers'));

describe('customer directory', () => {
  beforeEach(() => {
    vi.useFakeTimers(); vi.clearAllMocks(); setup();
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); this.querySelector<HTMLElement>('button')?.focus(); };
    HTMLDialogElement.prototype.close = function () { this.removeAttribute('open'); };
  });
  afterEach(() => { vi.useRealTimers(); });

  it('renders customer table rows with valid/invalid format indicators and missing email', () => {
    render(<CustomerTable items={[jane, invalid]} onSelect={vi.fn()} />);
    const rows = screen.getAllByRole('row');
    expect(rows).toHaveLength(3);
    expect(within(rows[1]).getByRole('button', { name: 'Open customer profile for Jane Doe' })).toBeInTheDocument();
    expect(rows[1]).toHaveTextContent('+1 (555) 123-4567');
    expect(rows[1]).toHaveTextContent('Valid phone format');
    expect(rows[2]).toHaveTextContent('ORIGINAL-invalid');
    expect(rows[2]).toHaveTextContent('Invalid phone format');
    expect(rows[2]).toHaveTextContent('No email provided');
  });
  it('renders responsive cards and exposes a customer selection action', () => {
    const select = vi.fn();
    render(<ul><CustomerCard customer={invalid} onSelect={select} /></ul>);
    expect(screen.getByRole('listitem')).toHaveTextContent('ORIGINAL-invalid');
    expect(screen.getByText('Invalid phone format')).toBeInTheDocument();
    expect(screen.getByText('No email provided')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Open customer profile/ }));
    expect(select).toHaveBeenCalledWith(invalid);
  });
  it('mandatory: renders rows and sends only the final rapid debounced search request', async () => {
    mount(); await tick();
    expect(screen.getByRole('table')).toHaveTextContent('Jane Doe');
    search('J'); await tick(100); search('Ja'); await tick(100); search(' Jane ');
    await tick(297); expect(directoryRequests()).toHaveLength(1);
    await tick(1);
    expect(directoryRequests()).toHaveLength(2);
    expect(new URL(directoryRequests()[1][0], 'http://localhost').searchParams.get('search')).toBe('Jane');
    expect(directoryRequests()[1][1]?.signal).toBeInstanceOf(AbortSignal);
  });
  it('paginates using totalCount and atomically resets the page for effective search', async () => {
    setup(url => response({ totalCount: 51, page: Number(url.searchParams.get('page')) }));
    const { cache } = mount(); await tick();
    fireEvent.click(screen.getByRole('button', { name: 'Next' })); await tick();
    expect(screen.getByText('Page 2 of 2')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Next' })).toBeDisabled();
    search('jane'); await tick(300);
    const url = new URL(directoryRequests().at(-1)![0], 'http://localhost');
    expect(url.searchParams.get('page')).toBe('1'); expect(url.searchParams.get('pageSize')).toBe('50');
    expect(url.searchParams.get('search')).toBe('jane');
    expect(directoryRequests().some(([path]) => path.includes('page=2') && path.includes('search='))).toBe(false);
    expect(cache.getQueryData(customerDirectoryKey('tenant', 'jane', 1, 50))).toBeDefined();
    search(' jane '); await tick(300); expect(directoryRequests()).toHaveLength(3);
  });
  it('shows loading, then an empty directory', async () => {
    let resolve!: (value: unknown) => void;
    setup(() => new Promise(r => { resolve = r; })); mount();
    expect(screen.getByText('Loading customers…')).toBeInTheDocument();
    await act(async () => resolve(response({ items: [], totalCount: 0 }))); await tick();
    expect(screen.getByText('No customers yet')).toBeInTheDocument();
  });
  it('distinguishes no matches and clears search', async () => {
    setup(url => url.searchParams.has('search') ? response({ items: [], totalCount: 0 }) : response());
    mount(); await tick(); search('nobody'); await tick(300);
    expect(screen.getByText('No matching customers')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Clear search' })); await tick(300);
    expect(screen.getByRole('table')).toHaveTextContent('Jane Doe');
    expect(new URL(directoryRequests().at(-1)![0], 'http://localhost').searchParams.has('search')).toBe(false);
  });
  it('shows an error and retries successfully', async () => {
    setup(() => Promise.reject(new Error('offline'))); mount(); await tick();
    expect(screen.getByRole('alert')).toHaveTextContent('Unable to load customers.');
    setup(); fireEvent.click(screen.getByRole('button', { name: 'Try again' })); await tick();
    expect(screen.getByRole('table')).toHaveTextContent('Jane Doe');
  });
  it('aborts obsolete search and ignores its late response even when transport ignores cancellation', async () => {
    let resolveOld!: (value: unknown) => void; let oldSignal: AbortSignal | null | undefined;
    setup((url, signal) => {
      if (url.searchParams.get('search') === 'old') { oldSignal = signal; return new Promise(resolve => { resolveOld = resolve; }); }
      return response({ items: [], totalCount: 0 });
    });
    mount(); await tick(); search('old'); await tick(300); search('new'); await tick(300);
    expect(oldSignal?.aborted).toBe(true);
    expect(screen.getByText('No matching customers')).toBeInTheDocument();
    await act(async () => resolveOld(response())); await tick();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
    expect(screen.getByText('No matching customers')).toBeInTheDocument();
  });
  it('opens the accessible dossier, restores focus on close and supports Escape', async () => {
    mount(); await tick();
    const trigger = screen.getAllByRole('button', { name: 'Open customer profile for Jane Doe' })[0];
    trigger.focus(); fireEvent.click(trigger);
    await tick();
    expect(screen.getByRole('dialog', { name: 'Jane Doe' })).toHaveAccessibleDescription('Contact information, appointment history and private owner notes.');
    fireEvent.click(screen.getByRole('button', { name: 'Close customer profile' }));
    expect(trigger).toHaveFocus();
    fireEvent.click(trigger); fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument(); expect(trigger).toHaveFocus();
  });
  it('uses authenticated tenant scope and clears directory state on tenant replacement', async () => {
    const view = mount(<CustomersPage />); await tick(); await tick();
    expect(view.cache.getQueryData(customerDirectoryKey('tenant', '', 1, 50))).toBeDefined();
    search('Jane'); await tick(300);
    await act(async () => { view.cache.setQueryData(['/api/v1/auth/me'], { businessId: 'other', role: 'Owner' }); }); await tick();
    expect(screen.getByRole('searchbox')).toHaveValue('');
    expect(view.cache.getQueryData(customerDirectoryKey('other', '', 1, 50))).toBeDefined();
  });
});
