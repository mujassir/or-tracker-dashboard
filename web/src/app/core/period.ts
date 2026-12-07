import { Injectable, signal } from '@angular/core';
import { iso } from '../shared/format';

export interface DateRange { from: string; to: string; }

/**
 * The period every screen reads (Doctors, Dashboard, Patients): chosen once in the top header, next to the doctor being viewed.
 * Kept for the browser tab, so a reload keeps it. With nothing kept it is the last 7 days, today included.
 */
@Injectable({ providedIn: 'root' })
export class Period {
  private static readonly KEY = 'ortracker.period';
  readonly range = signal<DateRange>(Period.load() ?? Period.lastDays(7));

  /** Returns an error message when the period cannot be used, otherwise applies it and returns null. */
  set(from: string, to: string): string | null {
    if (!from || !to) return 'Pick both a start and an end date.';
    if (from > to) return 'The start date is after the end date.';
    const days = (Date.parse(to) - Date.parse(from)) / 86_400_000;
    if (days > 366) return 'Pick a period of one year at most.';
    const cur = this.range();
    if (cur.from !== from || cur.to !== to) {
      const next = { from, to };
      this.range.set(next);
      try { sessionStorage.setItem(Period.KEY, JSON.stringify(next)); } catch { /* storage unavailable */ }
    }
    return null;
  }

  static lastDays(n: number): DateRange {
    return { from: iso(new Date(Date.now() - (n - 1) * 86_400_000)), to: iso(new Date()) };
  }

  private static load(): DateRange | null {
    try {
      const raw = sessionStorage.getItem(Period.KEY);
      const v = raw ? (JSON.parse(raw) as Partial<DateRange>) : null;
      return v && typeof v.from === 'string' && typeof v.to === 'string' && v.from <= v.to ? { from: v.from, to: v.to } : null;
    } catch { return null; }
  }
}
