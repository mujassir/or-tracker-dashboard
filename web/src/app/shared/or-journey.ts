import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { Auth, isDoctor } from '../core/auth';
import { ErPatient } from '../core/er-models';
import { Viewing } from '../core/viewing';

/** Opens the OR journey of an ER patient. It shows one doctor's patients: an admin goes on as the surgeon, as from the OR Book. */
export function injectOpenOrJourney(): (p: ErPatient) => void {
  const router = inject(Router), viewing = inject(Viewing), auth = inject(Auth);
  return p => {
    const o = p.orJourney;
    if (!o) return;
    if (!isDoctor(auth.user())) viewing.set({ doctorId: o.doctorId, name: o.doctor ?? `Doctor ${o.doctorId}` });
    void router.navigate(['/journey'], { queryParams: { reservation: o.reservationId, patient: p.mrn } });
  };
}
