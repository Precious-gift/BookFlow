import { useState } from 'react';
import { fireEvent, render, screen } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { CustomerInfoForm } from './customer-info-form';
import type { CustomerInfo } from '@/lib/validations/customer-info';

function setup(initial: CustomerInfo = { fullName: '', phone: '', phoneRegion: '', email: '' }) {
  const onSubmit = vi.fn();
  const onChange = vi.fn();
  function Harness() {
    const [value, setValue] = useState(initial);
    return <CustomerInfoForm value={value} onChange={next => { onChange(next); setValue(next); }} onSubmit={onSubmit} onBack={vi.fn()} />;
  }
  render(<Harness />);
  return { onSubmit, onChange };
}
const fill = (field: string, value: string) => fireEvent.change(document.querySelector(`#customer-${({ 'Full Name': 'full-name', Email: 'email' } as Record<string, string>)[field]}`)!, { target: { value } });

it('renders exactly three customer information inputs plus a region selector inside Phone Number', () => {
  setup();
  expect(document.querySelector('#customer-full-name')).toBeVisible();
  expect(document.querySelector('#customer-phone')).toHaveAttribute('type', 'tel');
  expect(document.querySelector('#customer-email')).toBeVisible();
  expect(document.querySelectorAll('#customer-full-name, #customer-phone, #customer-email')).toHaveLength(3);
  expect(screen.getByRole('combobox', { name: 'Country or region for phone number' })).toHaveAttribute('required');
});

it('rejects blank required values and whitespace-only name and phone inline', () => {
  setup(); fireEvent.click(screen.getByRole('button', { name: /Continue to Review/ }));
  expect(screen.getByText('Full Name is required.')).toBeVisible();
  expect(screen.getByText('Phone Number is required.')).toBeVisible();
  fill('Full Name', '   '); fireEvent.change(document.querySelector('#customer-phone')!, { target: { value: '   ' } });
  fireEvent.click(screen.getByRole('button', { name: /Continue to Review/ }));
  expect(screen.getByText('Full Name is required.')).toBeVisible();
  expect(screen.getByText('Phone Number is required.')).toBeVisible();
});

it('rejects malformed email and accepts an empty optional email', () => {
  const { onSubmit } = setup({ fullName: 'A Guest', phone: '+234 801 555 0100', phoneRegion: 'NG', email: 'bad-email' });
  fireEvent.click(screen.getByRole('button', { name: /Continue to Review/ }));
  expect(screen.getByText('Enter a valid email address.')).toBeVisible(); expect(onSubmit).not.toHaveBeenCalled();
  fill('Email', ''); fireEvent.click(screen.getByRole('button', { name: /Continue to Review/ }));
  expect(onSubmit).toHaveBeenCalledWith({ fullName: 'A Guest', phone: '+234 801 555 0100', phoneRegion: 'NG', email: '' });
});

it('rejects names over 100 characters without truncating and requires a region', () => {
  setup({ fullName: 'x'.repeat(101), phone: '5551234', phoneRegion: '', email: '' });
  fireEvent.click(screen.getByRole('button', { name: /Continue to Review/ }));
  expect(screen.getByText('Full Name must not exceed 100 characters.')).toBeVisible();
  expect(document.querySelector('#customer-full-name')).toHaveValue('x'.repeat(101));
  expect(screen.getByText('Choose a country or region.')).toBeVisible();
});

it('preserves raw international phone text and rejects extensions', () => {
  const { onSubmit } = setup({ fullName: 'A Guest', phone: '  +234 (801) 555-0100  ', phoneRegion: 'NG', email: '' });
  fireEvent.click(screen.getByRole('button', { name: /Continue to Review/ }));
  expect(onSubmit).toHaveBeenCalledWith({ fullName: 'A Guest', phone: '  +234 (801) 555-0100  ', phoneRegion: 'NG', email: '' });
  fireEvent.change(document.querySelector('#customer-phone')!, { target: { value: '+234 801 555 0100 ext 12' } });
  fireEvent.click(screen.getByRole('button', { name: /Continue to Review/ }));
  expect(screen.getByText('Phone extensions are not supported.')).toBeVisible();
});
