import { AppointmentList } from './appointment-list';
import type { AppointmentPage } from '@/lib/appointments';

export function AgendaView({ data, timeZone, currencyCode, currencySymbol, selectedId, onSelect, onPage }: { data: AppointmentPage; timeZone: string; currencyCode: string; currencySymbol: string; selectedId: string | null; onSelect: (id: string) => void; onPage: (page: number) => void }) {
  const first = data.totalCount ? (data.page - 1) * data.pageSize + 1 : 0;
  const last = Math.min((data.page - 1) * data.pageSize + data.items.length, data.totalCount);
  return <div className="space-y-4"><AppointmentList items={data.items} timeZone={timeZone} currencyCode={currencyCode} currencySymbol={currencySymbol} selectedId={selectedId} onSelect={onSelect} />
    <div className="flex flex-wrap items-center justify-between gap-3 text-sm"><span>Showing {first}–{last} of {data.totalCount} appointments</span><div className="flex gap-2"><button className="min-h-11 rounded-md border border-border px-4 disabled:opacity-50" disabled={data.page <= 1} onClick={() => onPage(data.page - 1)}>Previous</button><span className="self-center">Page {data.page}</span><button className="min-h-11 rounded-md border border-border px-4 disabled:opacity-50" disabled={data.page * data.pageSize >= data.totalCount} onClick={() => onPage(data.page + 1)}>Next</button></div></div>
  </div>;
}
