'use client';

import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import Link from 'next/link';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Modal } from '@/components/ui/modal';
import { ServiceFormModal } from '@/components/services/service-form-modal';
import { ServiceList } from '@/components/services/service-list';
import {
  formValuesToRequest,
  getServiceErrorMessage,
  type Service,
  type ServiceFormValues,
  useCreateService,
  useServices,
  useUpdateService,
} from '@/lib/services';
import { useBusinessProfile } from '@/lib/business-profile';

function AlertBanner({ children }: { children: React.ReactNode }) {
  return (
    <div role="alert" className="rounded-lg border border-status-cancelled-border bg-status-cancelled-bg p-3 text-sm text-status-cancelled-text">
      {children}
    </div>
  );
}

function ServicesLoading() {
  return (
    <div aria-label="Loading services" aria-busy="true" className="grid gap-3">
      {[1, 2, 3].map((item) => (
        <Card key={item} className="h-24 animate-pulse bg-surface-secondary">
          <div className="h-4 w-1/3 rounded bg-surface-tertiary" />
          <div className="mt-4 h-3 w-1/2 rounded bg-surface-tertiary" />
        </Card>
      ))}
    </div>
  );
}

export default function ServicesPage() {
  const queryClient = useQueryClient();
  const servicesQuery = useServices();
  const profileQuery = useBusinessProfile();
  const createMutation = useCreateService(queryClient);
  const updateMutation = useUpdateService(queryClient);
  const [formOpen, setFormOpen] = useState(false);
  const [formMode, setFormMode] = useState<'create' | 'edit'>('create');
  const [selectedService, setSelectedService] = useState<Service | null>(null);
  const [statusTarget, setStatusTarget] = useState<Service | null>(null);
  const [statusError, setStatusError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);

  const services = servicesQuery.data ?? [];
  const activeCount = services.filter((service) => service.isActive).length;
  const inactiveCount = services.length - activeCount;
  const mutatingServiceId = updateMutation.isPending ? updateMutation.variables?.id : undefined;

  const openCreate = () => {
    setFeedback(null);
    setFormMode('create');
    setSelectedService(null);
    setFormOpen(true);
  };

  const openEdit = (service: Service) => {
    setFeedback(null);
    setFormMode('edit');
    setSelectedService(service);
    setFormOpen(true);
  };

  const submitForm = async (values: ServiceFormValues) => {
    const request = formValuesToRequest(values);
    if (formMode === 'create') {
      await createMutation.mutateAsync(request);
      setFeedback('Service created successfully.');
    } else if (selectedService) {
      await updateMutation.mutateAsync({ id: selectedService.id, request });
      setFeedback('Service updated successfully.');
    }
    setFormOpen(false);
  };

  const confirmStatusChange = async () => {
    if (!statusTarget) return;
    setStatusError(null);
    try {
      await updateMutation.mutateAsync({
        id: statusTarget.id,
        request: {
          name: statusTarget.name,
          durationMinutes: statusTarget.durationMinutes,
          price: typeof statusTarget.price === 'number' ? statusTarget.price.toFixed(2) : statusTarget.price,
          isActive: !statusTarget.isActive,
        },
      });
      setFeedback(`${statusTarget.name} is now ${statusTarget.isActive ? 'inactive' : 'active'}.`);
      setStatusTarget(null);
    } catch (error) {
      setStatusError(getServiceErrorMessage(error, 'Unable to update service status.'));
    }
  };

  const queryError = servicesQuery.error;
  const formPending = createMutation.isPending || updateMutation.isPending;
  const currency = profileQuery.data?.currencyCode && profileQuery.data.currencySymbol
    ? { code: profileQuery.data.currencyCode, symbol: profileQuery.data.currencySymbol }
    : undefined;

  return (
    <div className="space-y-6">
      <div className="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <div className="mb-2 flex items-center gap-2 text-xs text-text-muted">
            <Link href="/portal" className="hover:text-text-primary">Portal</Link>
            <span aria-hidden="true">›</span>
            <span className="font-medium text-text-primary">Services</span>
          </div>
          <h1 className="text-2xl font-bold tracking-tight text-text-primary sm:text-3xl">Services</h1>
          <p className="mt-1 max-w-2xl text-sm text-text-secondary">Manage the services available for customer booking on your public booking page.</p>
          {!servicesQuery.isLoading && !queryError && (
            <p className="mt-3 text-xs text-text-secondary">
              Total services: <span className="font-semibold text-text-primary">{services.length}</span>
              <span className="mx-2 text-border">•</span>
              Active: <span className="font-semibold text-emerald-700">{activeCount}</span>
              <span className="mx-2 text-border">•</span>
              Inactive: <span className="font-semibold text-text-secondary">{inactiveCount}</span>
            </p>
          )}
        </div>
        <Button onClick={openCreate} className="w-full sm:w-auto">+ Add Service</Button>
      </div>

      {feedback && <div role="status" aria-live="polite" className="rounded-lg border border-emerald-200 bg-emerald-50 p-3 text-sm text-emerald-800">{feedback}</div>}
      {queryError && (
        <AlertBanner>
          <p className="font-medium">Unable to load your services.</p>
          <p className="mt-1">{getServiceErrorMessage(queryError, 'Please try again.')}</p>
          <Button variant="secondary" size="sm" className="mt-3" onClick={() => servicesQuery.refetch()}>Try again</Button>
        </AlertBanner>
      )}
      {statusError && <AlertBanner>{statusError}</AlertBanner>}

      {servicesQuery.isLoading ? (
        <ServicesLoading />
      ) : !queryError ? (
        <ServiceList
          services={services}
          currency={currency}
          currencyLoading={profileQuery.isLoading}
          mutatingServiceId={mutatingServiceId}
          onEdit={openEdit}
          onToggle={setStatusTarget}
          onCreate={openCreate}
        />
      ) : null}

      <ServiceFormModal
        key={`${formOpen ? 'open' : 'closed'}-${formMode}-${selectedService?.id ?? 'new'}`}
        isOpen={formOpen}
        mode={formMode}
        service={selectedService}
        isPending={formPending}
        onClose={() => setFormOpen(false)}
        onSubmit={submitForm}
      />

      <Modal
        isOpen={Boolean(statusTarget)}
        onClose={() => !updateMutation.isPending && setStatusTarget(null)}
        title={statusTarget?.isActive ? 'Deactivate service?' : 'Reactivate service?'}
        description={statusTarget?.isActive
          ? 'This service will remain in your catalog but will be hidden from public booking.'
          : 'This service will become available for customers to book again.'}
        confirmLabel={statusTarget?.isActive ? 'Deactivate' : 'Reactivate'}
        confirmVariant={statusTarget?.isActive ? 'destructive' : 'primary'}
        loading={updateMutation.isPending}
        error={statusError}
        onConfirm={confirmStatusChange}
      >
        <p className="text-sm text-text-secondary">{statusTarget?.name}</p>
      </Modal>

      {profileQuery.isError && !profileQuery.isLoading && (
        <p role="status" className="text-xs text-text-muted">Business currency is unavailable, so prices are temporarily hidden.</p>
      )}
    </div>
  );
}
