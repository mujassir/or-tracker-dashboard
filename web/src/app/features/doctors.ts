import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { DoctorList, DoctorRow } from '../core/models';
import { PageCache } from '../core/page-cache';
import { Period } from '../core/period';
import { Viewing } from '../core/viewing';
import { PeriodPicker } from '../shared/period-picker';

type SortKey = 'doctorName' | 'specialty' | 'clinic' | 'admissionRequests' | 'requested' | 'admitted' | 'cancelled' | 'emergency' | 'upcomingOperations';
/** What the page showed, to come back to it. */
interface DoctorsView { query: string; applied: string; sort: { key: SortKey; desc: boolean }; page: number; pageSize: number; }

/** Issue #2: every doctor with surgical patients in the period, counted as the Patients list counts them. Pick one to view the app as that doctor. */
@Component({
  selector: 'v-doctors',
  imports: [FormsModule, PeriodPicker],
  template: `
    <h1>Doctors</h1>
    <p class="muted sub">Doctors with surgeries in the period, counted as their Patients list counts them: by surgery date, for any part in the case (surgeon, OR team, requesting or admitting doctor). Medical admissions are not counted. Pick a doctor to see the OR Tracker as they would.</p>
    <div class="top-row">
      <input type="search" name="q" aria-label="Search doctor, specialty or clinic" [value]="query()" (input)="search($any($event.target).value)" placeholder="Doctor, specialty or clinic" />
      <v-period-picker />
    </div>

    @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }

    @if (busy() && !data()) { <p class="card muted" role="status"><span class="v-spin" aria-hidden="true"></span> Loading from HIS…</p> }
    @if (data(); as d) {
      <p class="faint" role="status">
        @if (d.total) { {{ first() }}–{{ last() }} of {{ d.total }} doctors } @else { No doctors }
        @if (applied()) { matching “{{ applied() }}” } · {{ d.from }} to {{ d.to }}{{ busy() ? ' · loading…' : '' }}
      </p>
      <div class="table-wrap">
        <table class="data">
          <thead>
            <tr>
              <th><button type="button" (click)="sortBy('doctorName')">Doctor{{ arrow('doctorName') }}</button></th>
              <th><button type="button" (click)="sortBy('specialty')">Specialty{{ arrow('specialty') }}</button></th>
              <th><button type="button" (click)="sortBy('clinic')">Main clinic{{ arrow('clinic') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('admissionRequests')" title="Surgeries in the period, not cancelled: the Patients list's All tab">Surgical patients{{ arrow('admissionRequests') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('requested')" title="Of those, not yet admitted">Not yet admitted{{ arrow('requested') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('admitted')" title="Of those, admitted">Admitted{{ arrow('admitted') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('cancelled')" title="Surgeries in the period that were cancelled (not in Surgical patients)">Cancelled{{ arrow('cancelled') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('emergency')" title="Of the surgical patients, emergencies">Emergency{{ arrow('emergency') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('upcomingOperations')" title="The Patients list's Upcoming tab: surgery in the next 30 days, not yet done (whatever the period)">Upcoming operations{{ arrow('upcomingOperations') }}</button></th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (r of d.doctors; track r.doctorId) {
              <tr [class.selected]="viewing.doctor()?.doctorId === r.doctorId">
                <td class="doc"><strong>{{ r.doctorName }}</strong></td>
                <td>{{ r.specialty || '—' }}</td>
                <td>{{ r.clinic || '—' }}</td>
                <td class="num"><strong>{{ r.admissionRequests }}</strong></td>
                <td class="num">{{ r.requested }}</td>
                <td class="num">{{ r.admitted }}</td>
                <td class="num">{{ r.cancelled }}</td>
                <td class="num">{{ r.emergency }}</td>
                <td class="num">{{ r.upcomingOperations }}</td>
                <td class="act"><button class="btn view-btn" type="button" (click)="view(r)" [attr.aria-label]="'View dashboard as ' + r.doctorName" title="View this doctor's dashboard"><svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/></svg>View</button></td>
              </tr>
            } @empty {
              <tr><td colspan="10" class="muted">
                @if (applied()) { No doctor matches “{{ applied() }}” in this period. } @else { No doctor has surgical patients in this period. }
              </td></tr>
            }
          </tbody>
        </table>
      </div>
      <nav class="pager" aria-label="Pages of doctors">
        <label class="size">Rows
          <select name="pageSize" [ngModel]="pageSize()" (ngModelChange)="setPageSize($event)">
            @for (n of sizes; track n) { <option [ngValue]="n">{{ n }}</option> }
          </select>
        </label>
        <span class="grow"></span>
        <button class="btn" type="button" (click)="goPage(1)" [disabled]="page() <= 1" aria-label="First page">«</button>
        <button class="btn" type="button" (click)="goPage(page() - 1)" [disabled]="page() <= 1" aria-label="Previous page">‹ Prev</button>
        @for (n of pages(); track $index) {
          @if (n === 0) { <span class="gap">…</span> }
          @else { <button class="btn num-btn" type="button" [class.on]="n === page()" [attr.aria-current]="n === page() ? 'page' : null" (click)="goPage(n)">{{ n }}</button> }
        }
        <button class="btn" type="button" (click)="goPage(page() + 1)" [disabled]="page() >= pageCount()" aria-label="Next page">Next ›</button>
        <button class="btn" type="button" (click)="goPage(pageCount())" [disabled]="page() >= pageCount()" aria-label="Last page">»</button>
      </nav>
    }
  `,
  styles: `
    h1 { margin: 0; } .sub { margin: 4px 0 16px; }
    .top-row { display: flex; flex-wrap: wrap; gap: 10px 16px; align-items: center; justify-content: space-between; margin-bottom: 12px; } .top-row > input { width: 240px; max-width: 100%; }
    @media (max-width: 640px) { .top-row > input { width: 100%; } }
    tr.selected td { background: var(--accent-soft); }
    td.doc { white-space: nowrap; }
    /* Ten columns fit the content area: the count headings wrap onto two short lines instead of widening the table. */
    table.data th { vertical-align: bottom; }
    table.data th, table.data td { padding-left: 10px; padding-right: 10px; }
    table.data th.num { white-space: normal; min-width: 64px; max-width: 104px; line-height: 1.35; font-size: 11.5px; letter-spacing: .03em; }
    table.data th.num, table.data td.num { padding-left: 8px; padding-right: 8px; }
    /* Counts centred under their headings (the app's numbers are right-aligned elsewhere). */
    table.data th.num, table.data td.num, table.data th.num button { text-align: center; }
    td.act { width: 1%; padding-left: 8px; }
    .view-btn { padding: 6px 10px; }
    .pager { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; margin-top: 12px; }
    .pager .grow { flex: 1; }
    .pager .size { display: flex; align-items: center; gap: 6px; color: var(--text-3); font-size: 13px; }
    .pager .gap { padding: 0 4px; color: var(--text-3); }
    .view-btn { display: inline-flex; align-items: center; gap: 6px; white-space: nowrap; }
    .pager .num-btn { min-width: 36px; justify-content: center; }
    .pager .num-btn.on { background: var(--accent); border-color: var(--accent); color: var(--on-accent); }
    .pager button:disabled { opacity: .45; cursor: default; }
  `,
})
export class DoctorsPage {
  private api = inject(Api);
  private router = inject(Router);
  private cache = inject(PageCache);
  /** An answer this young is shown without asking the server again. */
  private static readonly FRESH_MS = 60_000;
  viewing = inject(Viewing);

  period = inject(Period);
  readonly sizes = [10, 25, 50, 100];
  /** What is typed; the search runs on the server once typing pauses (applied). */
  query = signal('');
  applied = signal('');
  page = signal(1);
  pageSize = signal(10);
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<DoctorList | null>(null);
  sort = signal<{ key: SortKey; desc: boolean }>({ key: 'admissionRequests', desc: true });
  private typing?: ReturnType<typeof setTimeout>;
  private seq = 0;

  pageCount = computed(() => Math.max(1, Math.ceil((this.data()?.total ?? 0) / this.pageSize())));
  first = computed(() => (this.page() - 1) * this.pageSize() + 1);
  last = computed(() => Math.min(this.page() * this.pageSize(), this.data()?.total ?? 0));
  /** Page numbers around the current one, with the first and last; 0 marks a gap. */
  pages = computed<number[]>(() => {
    const n = this.pageCount(), p = this.page();
    const set = [...new Set([1, p - 2, p - 1, p, p + 1, p + 2, n])].filter(x => x >= 1 && x <= n).sort((a, b) => a - b);
    return set.flatMap((x, i) => (i > 0 && x - set[i - 1] > 1 ? [0, x] : [x]));
  });

  /** Loads now and again whenever the period, search, sort or page changes; a new period starts at page 1. */
  constructor() {
    // Back on the page: the search, sort, page and page size it was left on.
    const v = this.cache.view<DoctorsView>('doctors');
    if (v) { this.query.set(v.query); this.applied.set(v.applied); this.sort.set(v.sort); this.page.set(v.page); this.pageSize.set(v.pageSize); }
    effect(() => {
      const view: DoctorsView = { query: this.query(), applied: this.applied(), sort: this.sort(), page: this.page(), pageSize: this.pageSize() };
      untracked(() => this.cache.keepView('doctors', view));
    });
    let lastRange: unknown = null;
    effect(() => {
      const range = this.period.range();
      if (lastRange !== null && range !== lastRange) untracked(() => this.page.set(1));
      lastRange = range;
      this.applied(); this.sort(); this.page(); this.pageSize();
      untracked(() => void this.load());
    });
  }

  /** Kept from earlier (same period, search, sort and page): shown at once, and asked for again quietly once a minute old. */
  async load(): Promise<void> {
    const seq = ++this.seq;
    const { key, desc } = this.sort();
    const params = { ...this.period.range(), q: this.applied(), sort: key, desc, page: this.page(), pageSize: this.pageSize() };
    const cacheKey = `doctors|${JSON.stringify(params)}`;
    const kept = this.cache.get<DoctorList>(cacheKey, DoctorsPage.FRESH_MS);
    this.error.set(null);
    if (kept) this.show(kept.data);
    if (kept?.fresh) { this.busy.set(false); return; }
    this.busy.set(!kept);
    try {
      const d = await this.cache.fetchOnce(cacheKey, () => firstValueFrom(this.api.get<DoctorList>('doctors', params)));
      if (seq !== this.seq) return; // a newer request is on its way
      this.show(d);
    }
    catch (e) { if (seq === this.seq && !kept) this.error.set(toApiError(e).message); }
    finally { if (seq === this.seq) this.busy.set(false); }
  }

  private show(d: DoctorList): void {
    this.data.set(d);
    if (d.page !== this.page()) this.page.set(d.page);
  }

  search(text: string): void {
    this.query.set(text);
    clearTimeout(this.typing);
    this.typing = setTimeout(() => { this.page.set(1); this.applied.set(text.trim()); }, 300);
  }

  goPage(n: number): void { this.page.set(Math.min(Math.max(1, n), this.pageCount())); }
  setPageSize(n: number): void { this.page.set(1); this.pageSize.set(Number(n)); }

  sortBy(key: SortKey): void {
    const s = this.sort();
    const numeric = !['doctorName', 'specialty', 'clinic'].includes(key);
    this.page.set(1);
    this.sort.set({ key, desc: s.key === key ? !s.desc : numeric });
  }

  arrow(key: SortKey): string {
    const s = this.sort();
    return s.key === key ? (s.desc ? ' ↓' : ' ↑') : '';
  }

  view(r: DoctorRow): void {
    this.viewing.set({ doctorId: r.doctorId, name: r.doctorName });
    void this.router.navigate(['/dashboard']);
  }
}
