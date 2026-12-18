import { AdminBusinessDetails } from '@/components/admin/admin-business-details';

export default async function BusinessDetailsPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  return <AdminBusinessDetails id={id} />;
}
