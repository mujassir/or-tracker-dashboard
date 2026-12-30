import { Component, computed, inject, input, signal } from '@angular/core';
import { DateRange, Period } from '../core/period';

/** The ER API reads at most this many days at once (ErKpiService.MaxDays). */
export const ER_MAX_DAYS = 184;
export const PRESETS = [{ days: 7, label: '7 days' }, { days: 30, label: '30 days' }, { days: 90, label: '3 months' }, { days: 182, label: '6 months' }];
export const presetOf = (r: DateRange): number | null => PRESETS.find(p => { const l = Period.lastDays(p.days); return l.from === r.from && l.to === r.to; })?.days ?? null;
/** What is wrong with typed dates, or null. */
export const rangeError = (from: string, to: string, maxDays: number): string | null =>
  !from || !to ? 'Pick both a start and an end date.' : from > to ? 'The start date is after the end date.'
    : Math.round((Date.parse(to) - Date.parse(from)) / 86_400_000) + 1 > maxDays ? `Pick a period of ${maxDays} days at most.` : null;

/** The app's shared period, on the page: 7 days to 6 months at a click, or From and To. On the OR Dashboard, Doctors, ER Summary and the ER Doctor Board; the ER Dashboard looks the same but keeps its own. */
@Component({
  selector: 'v-period-picker',
  template: `
    <div class="tabs" role="group" aria-label="Period">
      @for (p of presets; track p.days) { <button type="button" [class.active]="preset() === p.days" [attr.aria-pressed]="preset() === p.days" (click)="last(p.days)">{{ p.label }}</button> }
    </div>
    <div class="dates" role="group" aria-label="Dates of the period">
      <label>From <input #f type="date" [value]="period.range().from" (change)="set(f.value, t.value)" [attr.aria-invalid]="error() ? true : null" /></label>
      <label>To <input #t type="date" [value]="period.range().to" (change)="set(f.value, t.value)" [attr.aria-invalid]="error() ? true : null" /></label>
    </div>
    @if (error()) { <span class="err" role="alert">{{ error() }}</span> }
  `,
  styles: `
    :host { display: flex; flex-wrap: wrap; gap: 8px 14px; align-items: center; justify-content: flex-end; }
    .tabs { margin: 0; flex: none; }
    .dates { display: flex; flex-wrap: wrap; gap: 8px 12px; } .dates label { display: inline-flex; align-items: center; gap: 6px; font-size: 12.5px; font-weight: 550; color: var(--text-2); }
    .err { flex-basis: 100%; text-align: right; font-size: 12.5px; color: var(--bad); }
    @media (max-width: 640px) { :host { justify-content: flex-start; } .err { text-align: left; } }
  `,
})
export class PeriodPicker {
  period = inject(Period);
  /** The most days the page's API reads at once. */
  maxDays = input(366);
  readonly presets = PRESETS;
  error = signal<string | null>(null);
  preset = computed(() => presetOf(this.period.range()));
  last(days: number): void { const r = Period.lastDays(days); this.set(r.from, r.to); }
  set(from: string, to: string): void { this.error.set(rangeError(from, to, this.maxDays()) ?? this.period.set(from, to)); }
}
