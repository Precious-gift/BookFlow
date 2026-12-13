import { MetricCard } from '@/components/ui/card';

export type Metrics = { todayAppointments: number; upcomingAppointments: number; totalCustomers: number; completedAppointments: number };
const cards: { title: string; key: keyof Metrics; subtext: string }[] = [
  { title: "Today's Appointments", key: 'todayAppointments', subtext: 'Non-cancelled today' },
  { title: 'Upcoming', key: 'upcomingAppointments', subtext: 'Future pending or confirmed' },
  { title: 'Active Customers', key: 'totalCustomers', subtext: 'All CRM customer records' },
  { title: 'Completed', key: 'completedAppointments', subtext: 'All time' },
];

export function MetricCardGrid({ data, loading }: { data?: Metrics; loading: boolean }) {
  return <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">{cards.map(card => <MetricCard key={card.key} title={card.title} value={data ? new Intl.NumberFormat('en-US').format(data[card.key]) : ''} subtext={card.subtext} loading={loading} />)}</div>;
}
