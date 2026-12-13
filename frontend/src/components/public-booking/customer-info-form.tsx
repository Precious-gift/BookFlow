'use client';

import { useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { InputField } from '@/components/ui/input-field';
import { customerInfoSchema, type CustomerInfo } from '@/lib/validations/customer-info';

export const regions = ('AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS YE YT ZA ZM ZW').split(' ');
const displayNames = new Intl.DisplayNames(['en'], { type: 'region' });
export const countryName = (code: string) => displayNames.of(code) ?? code;

export function CustomerInfoForm({ value, onChange, onSubmit, onBack }: {
  value: CustomerInfo;
  onChange: (value: CustomerInfo) => void;
  onSubmit: (value: CustomerInfo) => void;
  onBack: () => void;
}) {
  const [errors, setErrors] = useState<Partial<Record<keyof CustomerInfo, string>>>({});
  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const parsed = customerInfoSchema.safeParse(value);
    if (!parsed.success) {
      const next: Partial<Record<keyof CustomerInfo, string>> = {};
      for (const issue of parsed.error.issues) {
        const field = issue.path[0] as keyof CustomerInfo;
        next[field] ??= issue.message;
      }
      setErrors(next);
      return;
    }
    setErrors({});
    onSubmit(parsed.data);
  };
  const update = (field: keyof CustomerInfo, next: string) => {
    onChange({ ...value, [field]: next });
    setErrors(current => ({ ...current, [field]: undefined }));
  };
  return <form className="customer-form" noValidate onSubmit={submit}>
    <p className="customer-intro">Tell us how to reach you about your appointment.</p>
    <InputField id="customer-full-name" label="Full Name" required autoComplete="name"
      placeholder="Your full name" value={value.fullName} error={errors.fullName}
      helperText="Enter the name you’d like us to use." onChange={event => update('fullName', event.target.value)} />
    <div className="customer-phone-field">
      <label htmlFor="customer-phone" className="customer-field-label">Phone Number <span aria-hidden="true">*</span></label>
      <div className="customer-phone-control">
        <select id="customer-phone-region" aria-label="Country or region for phone number" value={value.phoneRegion}
          required aria-required="true"
          aria-invalid={errors.phoneRegion ? 'true' : undefined} aria-describedby={errors.phoneRegion ? 'customer-phone-region-error' : 'customer-phone-helper'}
          onChange={event => update('phoneRegion', event.target.value)}>
          <option value="">Choose region</option>
          {regions.map(code => <option key={code} value={code}>{countryName(code)} ({code})</option>)}
        </select>
        <input id="customer-phone" type="tel" autoComplete="tel" required value={value.phone}
          placeholder="Phone number" aria-invalid={errors.phone ? 'true' : undefined}
          aria-describedby={errors.phone ? 'customer-phone-error' : 'customer-phone-helper'}
          onChange={event => update('phone', event.target.value)} />
      </div>
      {errors.phone && <p id="customer-phone-error" className="customer-error" role="alert">{errors.phone}</p>}
      {errors.phoneRegion && <p id="customer-phone-region-error" className="customer-error" role="alert">{errors.phoneRegion}</p>}
      <p id="customer-phone-helper" className="customer-help">Choose the number’s region. It is required to normalize local numbers. Keep any international calling code, such as +1 or +234, as entered; extensions aren’t supported.</p>
    </div>
    <InputField id="customer-email" type="email" label="Email" optional autoComplete="email"
      placeholder="you@example.com" value={value.email} error={errors.email}
      helperText="Optional. We’ll use this for booking updates if provided." onChange={event => update('email', event.target.value)} />
    <div className="customer-form-actions">
      <Button variant="secondary" onClick={onBack}>Back to Date &amp; Time</Button>
      <Button type="submit">Continue to Review <span aria-hidden="true">→</span></Button>
    </div>
  </form>;
}
