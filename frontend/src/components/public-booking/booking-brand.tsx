import { useState } from 'react';
import { getInitials } from '@/lib/business-profile';
import type { PublicProfile } from '@/lib/public-booking';

export function BookingBrand({ profile }: { profile: PublicProfile }) {
  const [failed, setFailed] = useState<string | null>(null);
  const logo = profile.logoUrl;
  return <header className="brandbar"><div className="brand-inner">
    <span className="brand-mark" aria-hidden="true">
      {logo && /^https?:\/\//i.test(logo) && failed !== logo ?
        // External logos are loaded directly by the guest's browser.
        // eslint-disable-next-line @next/next/no-img-element
        <img src={logo} alt="" referrerPolicy="no-referrer" onError={() => setFailed(logo)} /> : getInitials(profile.name)}
    </span>
    <div><h1>{profile.name}</h1><span>Online booking portal</span></div>
  </div></header>;
}

export function BookingProgress({ step }: { step: 1 | 2 | 3 | 4 | 5 }) {
  const steps = ['Service', 'Date & Time', 'Customer information', 'Review & confirm', 'Booking request'];
  return <nav aria-label="Booking progress"><ol className="progress">
    {steps.map((name, index) => <li key={name} aria-current={step === index + 1 ? 'step' : undefined} data-complete={step > index + 1}>
      <b aria-hidden="true">{step > index + 1 ? '✓' : index + 1}</b>
      <span><small>Step {index + 1}</small><strong>{name}</strong></span>
    </li>)}
  </ol></nav>;
}
