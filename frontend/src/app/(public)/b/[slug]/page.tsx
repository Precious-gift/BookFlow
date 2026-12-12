import { Suspense } from 'react';
import BookingFlowClient from './booking-flow-client';

type RouteProps = { params: Promise<{ slug: string }> };

async function BusinessBooking({ params }: RouteProps) {
  const { slug } = await params;
  return <BookingFlowClient key={slug} slug={slug} />;
}

export default function PublicBookingPage(props: RouteProps) {
  return <Suspense fallback={<p role="status">Loading booking page…</p>}>
    <BusinessBooking {...props} />
  </Suspense>;
}
