import { Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { DoctorList, DoctorRow } from '../core/models';
import { Period } from '../core/period';
import { Viewing } from '../core/viewing';
import { Icon } from '../shared/icon';

/**
 * The header's "Viewing as" chip for the admin: a button that opens the period's doctors (as the Doctors page lists them), with a
 * search. Picking one views as that doctor on the same page. Not on the journey screen (the shell shows the plain chip there).
 */
@Component({
  selector: 'v-doctor-picker',
  imports: [RouterLink, Icon],
  host: { '(document:keydown.escape)': 'close()', '(document:click)': 'outside($event)' },
  template: `
    <button type="button" class="viewing" (click)="toggle()" [attr.aria-expanded]="open()" aria-haspopup="listbox"
            [title]="'Change the doctor you view as'">
      <v-icon name="eye" [size]="16" /> Viewing as <strong>{{ viewing.doctor()?.name }}</strong>
      <span class="caret" aria-hidden="true">▾</span>
    </button>
    @if (open()) {
      <div class="pop" role="dialog" aria-label="Change doctor">
        <input #q class="search" type="search" placeholder="Search doctors" aria-label="Search doctors" [value]="query()"
               (input)="search(q.value)" (keydown.arrowdown)="focusFirst($event)" />
        @if (error()) { <p class="msg bad" role="alert">{{ error() }}</p> }
        <ul class="list" role="listbox" aria-label="Doctors" [class.stale]="busy()">
          @for (d of doctors(); track d.doctorId) {
            <li role="option" [attr.aria-selected]="d.doctorId === viewing.doctor()?.doctorId">
              <button type="button" [class.on]="d.doctorId === viewing.doctor()?.doctorId" (click)="pick(d)">
                <span class="nm">{{ d.doctorName }}</span>
                <span class="sub">{{ d.specialty || d.clinic || '' }}@if (d.admissionRequests) { · {{ d.admissionRequests }} surgical {{ d.admissionRequests === 1 ? 'patient' : 'patients' }} }</span>
              </button>
            </li>
          } @empty {
            @if (!busy()) { <li class="msg">No doctor with surgeries in this period{{ query() ? ' matches “' + query() + '”' : '' }}.</li> }
          }
        </ul>
        @if (busy() && !doctors().length) { <p class="msg" role="status">Loading…</p> }
        <a class="all" routerLink="/doctors" (click)="close()">All doctors ›</a>
      </div>
    }
  `,
  styles: `
    :host { position: relative; display: inline-flex; }
    .viewing { all: unset; box-sizing: border-box; display: inline-flex; align-items: center; gap: 7px; padding: 6px 10px 6px 12px; border-radius: 10px;
               background: var(--accent-soft); color: var(--accent-strong); font-size: 13px; cursor: pointer;
               border: 1px solid color-mix(in srgb, var(--accent) 25%, transparent); }
    .viewing:hover { border-color: var(--accent); }
    .viewing:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .caret { font-size: 11px; opacity: .8; }
    .pop { position: absolute; top: calc(100% + 6px); left: 0; z-index: 30; width: 320px; max-width: calc(100vw - 24px); display: flex; flex-direction: column;
           gap: 6px; padding: 8px; border: 1px solid var(--border-strong); border-radius: var(--radius-sm); background: var(--surface-solid); box-shadow: var(--shadow-lg); }
    .search { box-sizing: border-box; width: 100%; padding: 7px 10px; border: 1px solid var(--border-strong); border-radius: 8px; background: var(--surface); color: var(--text); font: inherit; }
    .list { list-style: none; margin: 0; padding: 0; max-height: 320px; overflow-y: auto; }
    .list.stale { opacity: .6; }
    .list button { all: unset; box-sizing: border-box; width: 100%; display: flex; flex-direction: column; gap: 1px; padding: 7px 10px; border-radius: 6px; cursor: pointer; }
    .list button:hover, .list button:focus-visible { background: var(--surface-hover); }
    .list button.on { background: var(--accent-soft); }
    .list button.on .nm { color: var(--accent-strong); font-weight: 650; }
    .nm { font-size: 13.5px; color: var(--text); }
    .sub { font-size: 12px; color: var(--text-3); }
    .msg { margin: 0; padding: 8px 10px; font-size: 12.5px; color: var(--text-2); }
    .msg.bad { color: var(--bad); }
    .all { align-self: flex-end; padding: 2px 6px; font-size: 12.5px; font-weight: 600; }
  `,
})
export class DoctorPicker {
  private api = inject(Api);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);
  private period = inject(Period);
  viewing = inject(Viewing);

  private input = viewChild<ElementRef<HTMLInputElement>>('q');
  open = signal(false);
  query = signal('');
  doctors = signal<DoctorRow[]>([]);
  busy = signal(false);
  error = signal<string | null>(null);
  private seq = 0;
  private typing?: ReturnType<typeof setTimeout>;

  toggle(): void {
    if (this.open()) { this.close(); return; }
    this.open.set(true);
    this.query.set('');
    void this.load();
    setTimeout(() => this.input()?.nativeElement.focus());
  }

  close(): void { this.open.set(false); clearTimeout(this.typing); }

  /** A click outside the chip and its list closes the list. */
  outside(e: Event): void {
    if (this.open() && !this.host.nativeElement.contains(e.target as Node)) this.close();
  }

  search(text: string): void {
    this.query.set(text);
    clearTimeout(this.typing);
    this.typing = setTimeout(() => void this.load(), 250);
  }

  focusFirst(e: Event): void {
    e.preventDefault();
    this.host.nativeElement.querySelector<HTMLButtonElement>('.list button')?.focus();
  }

  /** The period's doctors, as the Doctors page lists them (by name here), at most 100. */
  private async load(): Promise<void> {
    const seq = ++this.seq;
    this.busy.set(true); this.error.set(null);
    try {
      const d = await firstValueFrom(this.api.get<DoctorList>('doctors', {
        ...this.period.range(), q: this.query().trim(), sort: 'doctorName', desc: false, page: 1, pageSize: 100,
      }));
      if (seq === this.seq) this.doctors.set(d.doctors);
    } catch (e) { if (seq === this.seq) this.error.set(toApiError(e).message); }
    finally { if (seq === this.seq) this.busy.set(false); }
  }

  /** View as this doctor on the same page (the page reloads for them). */
  pick(d: DoctorRow): void {
    this.close();
    if (d.doctorId !== this.viewing.doctor()?.doctorId) this.viewing.set({ doctorId: d.doctorId, name: d.doctorName });
  }
}
