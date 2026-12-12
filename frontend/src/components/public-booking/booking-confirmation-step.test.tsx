import { expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import { BookingConfirmationStep } from './booking-confirmation-step';
import type { BookingReceipt } from '@/lib/public-booking';

const receipt: BookingReceipt = { referenceCode: 'ABC12', status: 'Pending', startTimeUtc: '2027-11-07T06:00:00Z', endTimeUtc: '2027-11-07T07:30:00Z', serviceNameSnapshot: 'Server snapshot consultation', servicePriceSnapshot: 12500 };

it('shows the authoritative receipt in the business timezone and currency without controls', () => {
  render(<BookingConfirmationStep receipt={receipt} zone="America/New_York" currencyCode="CAD" currencySymbol="$" />);
  expect(screen.getByRole('heading', { name: 'Booking Request Received' })).toBeVisible();
  expect(screen.getByText('ABC12')).toBeVisible();
  expect(screen.getByText('Status: Pending')).toBeVisible();
  expect(screen.getByText('Server snapshot consultation')).toBeVisible();
  expect(screen.getByText('1 hour 30 min')).toBeVisible();
  expect(screen.getByText('$12,500.00 CAD')).toBeVisible();
  expect(screen.getByText('Sunday, November 7, 2027')).toBeVisible();
  expect(screen.getByText('1:00 AM – 2:30 AM (EST)')).toBeVisible();
  expect(screen.getByText('Your booking request has been submitted to the business owner and is awaiting confirmation.')).toBeVisible();
  expect(screen.queryAllByRole('button')).toHaveLength(0);
  expect(screen.queryAllByRole('link')).toHaveLength(0);
});

it('uses the authoritative response status and formats Lagos time and NGN', () => {
  render(<BookingConfirmationStep receipt={{ ...receipt, status: 'Pending', startTimeUtc: '2027-11-07T06:00:00Z', endTimeUtc: '2027-11-07T07:30:00Z', servicePriceSnapshot: 12500 }} zone="Africa/Lagos" currencyCode="NGN" currencySymbol="₦" />);
  expect(screen.getByText('7:00 AM – 8:30 AM (GMT+1)')).toBeVisible();
  expect(screen.getByText('₦12,500.00 NGN')).toBeVisible();
});
