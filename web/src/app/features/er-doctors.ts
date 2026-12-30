import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { ErDoctorList, ErDoctorRow, ErKpi, ErKpiId } from '../core/er-models';
import { PageCache } from '../core/page-cache';
import { Period } from '../core/period';
import { LoadingBox } from '../shared/loading-box';
import { ER_MAX_DAYS, PeriodPicker } from '../shared/period-picker';
import { fmtDate, fmtMinutes, fmtTime } from '../shared/format';

type SortKey = 'doctor' | 'inEr' | ErKpiId;
interface Kept { query: string; sort: { key: SortKey; desc: boolean }; }

/** ER Summary (/er-doctors): each ER doctor's visits of the period in figures, for admins; the ER's counterpart of the Doctors page. */
@Component({
  selector: 'v-er-doctors',
  imports: [PeriodPicker, LoadingBox],
  template: `
    @if (busy()) { <v-loading-box /> }
    <h1>ER Summary</h1>
    <p class="muted sub">Doctors with ER patients who arrived in the period. Each visit counts once, for the ER doctor on it in HIS.</p>
    <div class="top-row">
      <input type="search" aria-label="Search doctor" placeholder="Search doctor" [value]="query()" (input)="query.set($any($event.target).value)" />
      <v-period-picker [maxDays]="maxDays" />
    </div>
    @if (error()) { <p class="notice bad" role="alert">{{ error() }} <button type="button" class="btn" (click)="load()">Try again</button></p> }

    @if (data(); as d) {
      <p class="faint small info" role="status"><span>{{ rows().length }} of {{ d.doctors.length }} doctors · {{ day(d.from) }} to {{ day(d.to) }}</span><span>Read from HIS at {{ time(d.readAt) }}</span></p>
      <div class="table-wrap"><table class="data">
        <thead><tr>
          <th [attr.aria-sort]="aria('doctor')"><button type="button" (click)="sortBy('doctor')">Doctor{{ arrow('doctor') }}</button></th>
          @for (c of columns; track c.id) {
            <th class="num" [attr.aria-sort]="aria(c.id)"><button type="button" [title]="c.hint" (click)="sortBy(c.id)">{{ c.label }}{{ arrow(c.id) }}</button></th>
          }
          <th><span class="sr-only">Open</span></th>
        </tr></thead>
        <tbody>
          @for (r of rows(); track r.doctorId) {
            <tr>
              <td class="doc"><strong>{{ name(r) }}</strong></td>
              @for (c of columns; track c.id) { <td class="num" [title]="note(r, c.id)">{{ cell(r, c.id) }}</td> }
              <td class="act"><button type="button" class="btn" (click)="board(r)" [attr.aria-label]="'Patients of ' + name(r) + ' who arrived in the period'">Patients</button></td>
            </tr>
          } @empty { <tr><td [attr.colspan]="columns.length + 2" class="muted">{{ d.doctors.length ? 'No doctor matches this search.' : 'No ER patients arrived in this period.' }}</td></tr> }
          @if (rows().length && !query().trim()) {
            <tr class="total"><td>All ER doctors</td>@for (c of columns; track c.id) { <td class="num" [title]="note(d.all, c.id)">{{ cell(d.all, c.id) }}</td> }<td></td></tr>
          }
        </tbody>
      </table></div>
      <p class="faint small foot">Times are medians. With fewer than {{ d.minimumCases }} cases, a share shows its numbers instead. Point at a figure for the cases behind it.</p>
    }
  `,
  styles: `
    :host { display: block; min-height: 75vh; }
    .small { font-size: 12.5px; } .foot { margin-top: 10px; }
    .sub { margin: 4px 0 16px; }
    /* The search on the left edge of the table, the period on its right edge, on one line. */
    .top-row { display: flex; flex-wrap: wrap; gap: 10px 16px; align-items: center; justify-content: space-between; margin-bottom: 12px; } .top-row > input { width: 240px; max-width: 100%; }
    .info { display: flex; flex-wrap: wrap; gap: 2px 16px; justify-content: space-between; margin: 0 0 8px; }
    @media (max-width: 640px) { .top-row > input { width: 100%; } }
    td.doc { white-space: nowrap; } /* The button stays in sight when the table is wider than the screen. */
    td.act { width: 1%; white-space: nowrap; position: sticky; right: 0; background: var(--surface-solid); }
    table.data th { vertical-align: bottom; }
    table.data th.num { white-space: normal; min-width: 64px; max-width: 110px; line-height: 1.35; font-size: 11.5px; letter-spacing: .03em; }
    table.data th.num, table.data td.num { padding-left: 8px; padding-right: 8px; } table.data th.num, table.data td.num, table.data th.num button { text-align: center; }
  `,
})
export class ErDoctorsPage {
  private api = inject(Api);
  private cache = inject(PageCache);
  private router = inject(Router);
  private period = inject(Period);
  private seq = 0;

  readonly time = fmtTime;
  readonly maxDays = ER_MAX_DAYS;
  readonly day = (d: string) => fmtDate(d);
  readonly columns: { id: Exclude<SortKey, 'doctor'>; label: string; hint: string }[] = [
    { id: 'arrivals', label: 'ER patients', hint: 'ER visits that began in the period' },
    { id: 'inEr', label: 'In the ER now', hint: 'Of those, still in the ER' },
    { id: 'admitted', label: 'Admitted', hint: 'Share of finished visits that were admitted' },
    { id: 'doctor-time', label: 'Arrival to doctor', hint: 'Median time from arrival to the first doctor' },
    { id: 'seen-in-target', label: 'Seen within target', hint: 'Seen within the target of their triage level' },
    { id: 'boarding', label: 'Decision to leaving', hint: 'Admitted patients: median time from the decision to admit to leaving the ER' },
    { id: 'stay-home', label: 'Stay, not admitted', hint: 'Median time in the ER of patients seen and not admitted' },
    { id: 'unseen', label: 'Left unseen', hint: 'Share of finished visits with no doctor contact in HIS' },
    { id: 'returns', label: 'Returned', hint: 'Share of patients not admitted who came back soon after' },
  ];
  data = signal<ErDoctorList | null>(null);
  busy = signal(false);
  error = signal<string | null>(null);
  query = signal('');
  sort = signal<{ key: SortKey; desc: boolean }>({ key: 'arrivals', desc: true });

  constructor() {
    const kept = this.cache.view<Kept>('er-doctors');
    if (kept) { this.query.set(kept.query); this.sort.set(kept.sort); }
    effect(() => { const v: Kept = { query: this.query(), sort: this.sort() }; untracked(() => this.cache.keepView('er-doctors', v)); });
    effect(() => { this.period.range(); untracked(() => void this.load()); });
  }

  async load(): Promise<void> {
    const seq = ++this.seq, range = this.period.range(), key = `er-doctors|${range.from}|${range.to}`, kept = this.cache.get<ErDoctorList>(key, 60_000);
    this.error.set(null);
    this.data.set(kept?.data ?? null); // never another period's figures
    this.busy.set(!kept?.fresh);
    if (kept?.fresh) return;
    try {
      const d = await this.cache.fetchOnce(key, () => firstValueFrom(this.api.get<ErDoctorList>('er/doctors', { ...range })));
      if (seq === this.seq) this.data.set(d);
    } catch (e) { if (seq === this.seq) this.error.set(toApiError(e).message); } finally { if (seq === this.seq) this.busy.set(false); }
  }

  /** A visit can have no doctor in HIS (0). */
  name(r: ErDoctorRow): string { return r.doctor ?? (r.doctorId ? `Doctor ${r.doctorId}` : 'No doctor in HIS'); }

  rows = computed(() => {
    const q = this.query().trim().toLowerCase(), { key, desc } = this.sort();
    return (this.data()?.doctors ?? []).filter(r => this.name(r).toLowerCase().includes(q)).sort((a, b) => {
      const byName = this.name(a).localeCompare(this.name(b));
      if (key === 'doctor') return desc ? -byName : byName;
      const x = this.value(a, key), y = this.value(b, key);
      // Nothing measured goes last, whichever way the list is sorted.
      if (x === null || y === null) return x === y ? byName : x === null ? 1 : -1;
      return (desc ? y - x : x - y) || byName;
    });
  });

  sortBy(key: SortKey): void { const s = this.sort(); this.sort.set({ key, desc: s.key === key ? !s.desc : key !== 'doctor' }); }
  arrow(key: SortKey): string { const s = this.sort(); return s.key === key ? (s.desc ? ' ↓' : ' ↑') : ''; }
  aria(key: SortKey): string | null { const s = this.sort(); return s.key === key ? (s.desc ? 'descending' : 'ascending') : null; }

  private kpi(r: { kpis: ErKpi[] }, id: ErKpiId): ErKpi { return r.kpis.find(k => k.id === id)!; }
  private value(r: ErDoctorRow, id: Exclude<SortKey, 'doctor'>): number | null { return id === 'inEr' ? r.inEr : this.kpi(r, id).value; }
  cell(r: { inEr: number; kpis: ErKpi[] }, id: Exclude<SortKey, 'doctor'>): string {
    if (id === 'inEr') return String(r.inEr);
    const k = this.kpi(r, id);
    if (k.value === null) return '—';
    return k.unit === 'minutes' ? fmtMinutes(k.value) : k.unit === 'count' ? String(k.value) : k.cases < this.data()!.minimumCases ? `${k.count} of ${k.cases}` : `${k.value}%`;
  }
  note(r: { kpis: ErKpi[] }, id: Exclude<SortKey, 'doctor'>): string {
    if (id === 'inEr') return '';
    const k = this.kpi(r, id);
    return k.unit === 'count' ? '' : !k.cases ? 'Nothing to measure in HIS' : k.unit === 'percent' ? `${k.count} of ${k.cases}` : `${k.cases} cases`;
  }

  /** The ER Doctor Board on this doctor's patients of the period, those of the first column; who is in the ER now is above them. */
  board(r: ErDoctorRow): void {
    this.cache.keepView('er-board', { group: null, doctor: r.doctorId, level: null, step: 'arrived', page: 1 });
    void this.router.navigate(['/er-board']);
  }
}
