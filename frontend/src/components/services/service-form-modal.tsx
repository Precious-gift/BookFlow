'use client';

import { useState } from 'react';
import { z } from 'zod';
import { Button } from '@/components/ui/button';
import { InputField } from '@/components/ui/input-field';
import { Modal } from '@/components/ui/modal';
import {
  emptyServiceFormValues,
  getServiceFormErrors,
  serviceFormSchema,
  serviceToFormValues,
  type Service,
  type ServiceFormValues,
} from '@/lib/services';
import { getApiFieldErrors } from '@/lib/business-profile';

interface ServiceFormModalProps {
  isOpen: boolean;
  mode: 'create' | 'edit';
  service: Service | null;
  isPending?: boolean;
  onClose: () => void;
  onSubmit: (values: ServiceFormValues) => Promise<void>;
}

export function ServiceFormModal({ isOpen, mode, service, isPending = false, onClose, onSubmit }: ServiceFormModalProps) {
  const [values, setValues] = useState<ServiceFormValues>(() => service && mode === 'edit' ? serviceToFormValues(service) : emptyServiceFormValues());
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [submitError, setSubmitError] = useState<string | null>(null);

  const change = <K extends keyof ServiceFormValues>(field: K, value: ServiceFormValues[K]) => {
    setValues((current) => ({ ...current, [field]: value }));
    setErrors((current) => ({ ...current, [field]: '' }));
    setSubmitError(null);
  };

  const submit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const result = serviceFormSchema.safeParse(values);
    if (!result.success) {
      setErrors(getServiceFormErrors(result.error));
      return;
    }

    setErrors({});
    setSubmitError(null);
    try {
      await onSubmit(values);
    } catch (error) {
      if (error instanceof z.ZodError) {
        setErrors(getServiceFormErrors(error));
      } else {
        const apiFieldErrors = getApiFieldErrors(error);
        const fieldErrors = error && typeof error === 'object' && 'fieldErrors' in error
          ? (error as { fieldErrors?: Record<string, string> }).fieldErrors
          : undefined;
        setErrors(fieldErrors ?? apiFieldErrors);
        setSubmitError(error instanceof Error ? error.message : 'Unable to save this service.');
      }
    }
  };

  const formId = `service-form-${mode}`;

  return (
    <Modal
      isOpen={isOpen}
      onClose={onClose}
      title={mode === 'create' ? 'Add Service' : 'Edit Service'}
      description={mode === 'create' ? 'Add a service to your public booking catalog.' : 'Update the details customers see when booking.'}
      maxWidth="md"
      error={submitError}
      footer={(
        <>
          <Button variant="secondary" onClick={onClose} disabled={isPending}>Cancel</Button>
          <Button variant="primary" type="submit" form={formId} loading={isPending}>
            {mode === 'create' ? 'Create Service' : 'Save Changes'}
          </Button>
        </>
      )}
    >
      <form id={formId} onSubmit={submit} className="space-y-4">
        <InputField
          id="service-name"
          label="Service name"
          placeholder="e.g. Precision haircut"
          value={values.name}
          onChange={(event) => change('name', event.target.value)}
          error={errors.name}
          required
          disabled={isPending}
          autoFocus
        />
        <div className="grid gap-4 sm:grid-cols-2">
          <InputField
            id="service-duration"
            label="Duration in minutes"
            type="text"
            inputMode="numeric"
            placeholder="30"
            value={values.durationMinutes}
            onChange={(event) => change('durationMinutes', event.target.value)}
            error={errors.durationMinutes}
            helperText="Enter a whole number from 5 to 1440."
            required
            disabled={isPending}
          />
          <InputField
            id="service-price"
            label="Price"
            type="text"
            inputMode="decimal"
            placeholder="0.00"
            value={values.price}
            onChange={(event) => change('price', event.target.value)}
            error={errors.price}
            helperText="Use up to two decimal places."
            required
            disabled={isPending}
          />
        </div>
        <label className="flex min-h-[44px] items-center gap-3 rounded-lg border border-border bg-surface-secondary/50 px-3 text-sm text-text-primary">
          <input
            type="checkbox"
            checked={values.isActive}
            onChange={(event) => change('isActive', event.target.checked)}
            disabled={isPending}
            className="h-4 w-4 rounded border-border text-primary focus:ring-primary"
          />
          <span>
            <span className="block font-medium">Active service</span>
            <span className="block text-xs text-text-secondary">Active services appear on your public booking page.</span>
          </span>
        </label>
      </form>
    </Modal>
  );
}
