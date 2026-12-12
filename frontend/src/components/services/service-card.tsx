'use client';

import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { ServiceStatusBadge } from './service-status-badge';
import { formatServicePrice, type Service } from '@/lib/services';

interface ServiceCardProps {
  service: Service;
  currency?: { code: string; symbol: string };
  currencyLoading?: boolean;
  isMutating?: boolean;
  onEdit: (service: Service) => void;
  onToggle: (service: Service) => void;
}

export function ServiceCard({
  service,
  currency,
  currencyLoading = false,
  isMutating = false,
  onEdit,
  onToggle,
}: ServiceCardProps) {
  return (
    <Card className="p-4 sm:p-5">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <h3 className="truncate text-base font-semibold text-text-primary">{service.name}</h3>
          <div className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-2 text-sm text-text-secondary">
            <span>{service.durationMinutes} min</span>
            <span className="font-semibold text-text-primary">
              {currencyLoading ? 'Loading currency…' : currency ? formatServicePrice(service.price, currency.code, currency.symbol) : 'Price unavailable'}
            </span>
          </div>
        </div>
        <ServiceStatusBadge isActive={service.isActive} />
      </div>
      <div className="mt-4 flex flex-wrap justify-end gap-2 border-t border-border pt-3">
        <Button variant="ghost" size="sm" onClick={() => onEdit(service)} disabled={isMutating}>
          Edit
        </Button>
        <Button variant={service.isActive ? 'destructive' : 'secondary'} size="sm" onClick={() => onToggle(service)} loading={isMutating}>
          {service.isActive ? 'Deactivate' : 'Reactivate'}
        </Button>
      </div>
    </Card>
  );
}
