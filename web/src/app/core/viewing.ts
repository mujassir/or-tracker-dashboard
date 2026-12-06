import { Injectable, signal } from '@angular/core';

export interface ViewedDoctor { doctorId: number; name: string; }

/** The doctor the admin is "viewing as". Kept for the browser tab, so a reload keeps it. */
@Injectable({ providedIn: 'root' })
export class Viewing {
  private static readonly KEY = 'ortracker.viewing';
  readonly doctor = signal<ViewedDoctor | null>(Viewing.load());

  set(d: ViewedDoctor): void {
    this.doctor.set(d);
    try { sessionStorage.setItem(Viewing.KEY, JSON.stringify(d)); } catch { /* storage unavailable */ }
  }

  clear(): void {
    this.doctor.set(null);
    try { sessionStorage.removeItem(Viewing.KEY); } catch { /* storage unavailable */ }
  }

  private static load(): ViewedDoctor | null {
    try {
      const raw = sessionStorage.getItem(Viewing.KEY);
      return raw ? (JSON.parse(raw) as ViewedDoctor) : null;
    } catch { return null; }
  }
}
