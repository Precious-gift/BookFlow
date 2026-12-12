'use client';

import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { ServiceStatusBadge } from './service-status-badge';
import { ServiceCard } from './service-card';
import { formatServicePrice, type Service } from '@/lib/services';

interface ServiceListProps {
  services: Service[];
  currency?: { code: string; symbol: string };
  currencyLoading?: boolean;
  mutatingServiceId?: string;
  onEdit: (service: Service) => void;
  onToggle: (service: Service) => void;
  onCreate: () => void;
}

export function ServiceList({
  services,
  currency,
  currencyLoading = false,
  mutatingServiceId,
  onEdit,
  onToggle,
  onCreate,
}: ServiceListProps) {
  if (services.length === 0) {
    return (
      <Card className="py-12 text-center">
        <div className="mx-auto flex h-12 w-12 items-center justify-center rounded-full bg-primary-subtle text-primary">
          <span className="text-xl" aria-hidden="true">✦</span>
        </div>
        <h2 className="mt-4 text-lg font-semibold text-text-primary">No services yet</h2>
        <p className="mx-auto mt-2 max-w-md text-sm text-text-secondary">
          Add the services customers can book through your public booking page.
        </p>
        <Button className="mt-5" onClick={onCreate}>Add your first service</Button>
      </Card>
    );
  }

  return (
    <>
      <div className="hidden overflow-hidden rounded-xl border border-border bg-surface shadow-xs xl:block">
        <div className="flex items-center justify-between border-b border-border bg-primary-subtle/40 px-5 py-4">
          <div>
            <h2 className="text-sm font-semibold text-text-primary">Public offerings</h2>
            <p className="mt-0.5 text-xs text-text-secondary">Active services are available for customer booking.</p>
          </div>
          <span className="text-xs text-text-muted">{services.length} total</span>
        </div>
        <div className="overflow-x-auto">
          <table className="w-full min-w-[760px] text-left">
            <thead className="bg-surface-secondary text-[11px] uppercase tracking-wider text-text-secondary">
              <tr>
                <th className="px-5 py-3 font-semibold">Service name</th>
                <th className="px-5 py-3 font-semibold">Duration</th>
                <th className="px-5 py-3 font-semibold">Price</th>
                <th className="px-5 py-3 font-semibold">Status</th>
                <th className="px-5 py-3 text-right font-semibold">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border">
              {services.map((service) => {
                const isMutating = mutatingServiceId === service.id;
                return (
                  <tr key={service.id} className="align-middle hover:bg-surface-secondary/60">
                    <td className="px-5 py-4 font-semibold text-text-primary">{service.name}</td>
                    <td className="px-5 py-4 text-sm text-text-secondary">{service.durationMinutes} min</td>
                    <td className="px-5 py-4 text-sm font-semibold text-text-primary">
                      {currencyLoading ? 'Loading currency…' : currency ? formatServicePrice(service.price, currency.code, currency.symbol) : 'Price unavailable'}
                    </td>
                    <td className="px-5 py-4"><ServiceStatusBadge isActive={service.isActive} /></td>
                    <td className="px-5 py-4">
                      <div className="flex justify-end gap-2">
                        <Button variant="ghost" size="sm" onClick={() => onEdit(service)} disabled={isMutating}>Edit</Button>
                        <Button variant={service.isActive ? 'destructive' : 'secondary'} size="sm" onClick={() => onToggle(service)} loading={isMutating}>
                          {service.isActive ? 'Deactivate' : 'Reactivate'}
                        </Button>
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
        <div className="border-t border-border bg-primary-subtle/30 px-5 py-3 text-xs text-text-secondary">
          Inactive services remain visible here and are hidden from public booking.
        </div>
      </div>

      <div className="grid gap-3 xl:hidden">
        {services.map((service) => (
          <ServiceCard
            key={service.id}
            service={service}
            currency={currency}
            currencyLoading={currencyLoading}
            isMutating={mutatingServiceId === service.id}
            onEdit={onEdit}
            onToggle={onToggle}
          />
        ))}
      </div>
    </>
  );
}
