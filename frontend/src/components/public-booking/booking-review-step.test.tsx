import { expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { BookingReviewStep } from './booking-review-step';

it('shows booking details and exposes edit and confirmation actions', () => {
  const edit = vi.fn(); const confirm = vi.fn();
  render(<BookingReviewStep service={{ id: '1', name: 'Cut', durationMinutes: 90, price: 50 }} price="$50.00"
    date="2027-11-07" slot={{ startTimeUtc: '2027-11-07T06:00:00Z', endTimeUtc: '2027-11-07T07:30:00Z' }}
    zone="America/New_York" customer={{ fullName: 'Guest', phone: '+123456', phoneRegion: 'US', email: 'a@example.com' }}
    pending={false} blocked={false} onEdit={edit} onConfirm={confirm} />);
  for (const value of ['Cut', /1 hour 30 min/, /November 7, 2027/, /01:00 AM/, 'Guest', '+123456', 'a@example.com']) expect(screen.getAllByText(value)[0]).toBeVisible();
  fireEvent.click(screen.getByRole('button', { name: 'Edit service' }));
  fireEvent.click(screen.getByRole('button', { name: 'Edit date & time' }));
  fireEvent.click(screen.getByRole('button', { name: 'Edit customer information' }));
  expect(edit.mock.calls).toEqual([[1], [2], [3]]);
  fireEvent.click(screen.getByRole('button', { name: 'Confirm Booking' })); expect(confirm).toHaveBeenCalledOnce();
});

it('locks controls and announces submission while pending', () => {
  render(<BookingReviewStep service={{ id: '1', name: 'Cut', durationMinutes: 30, price: 5 }} price="$5"
    date="2027-11-07" slot={{ startTimeUtc: '2027-11-07T06:00:00Z', endTimeUtc: '2027-11-07T06:30:00Z' }} zone="UTC"
    customer={{ fullName: 'Guest', phone: '123', phoneRegion: 'US', email: '' }} pending blocked={false} onEdit={() => {}} onConfirm={() => {}} />);
  expect(screen.getByRole('status')).toHaveTextContent('Submitting');
  expect(screen.getByRole('button', { name: 'Confirm Booking' })).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Edit service' })).toBeDisabled();
});
