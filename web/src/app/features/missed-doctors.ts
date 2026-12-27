import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { MissedByDoctor, MissedDoctorCounts } from '../core/models';
import { PageCache } from '../core/page-cache';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtTime } from '../shared/format';

type SortKey = 'doctorName' | 'total' | 'notContacted' | 'noResponse' | 'responded' | 'emergency' | `stage:${string}`;
/** What the page showed, to come back to it. */
interface SummaryView { days: number; stage: string | null; query: string; sort: { key: SortKey; desc: boolean }; }

/**
 * Missed Summary: every doctor's missed opportunities in counts, as each doctor's own Missed opportunities page counts them, for the
 * same periods (1, 3, 6 or 12 months). A stage filters the doctors to those with requests stopped there; a doctor opens their page.
 */
@Component({
  selector: 'v-missed-doctors',
  template: `
    <div class="head">
      <div>
        <h1>Missed Summary</h1>
        <p class="muted">Each doctor's surgery requests that never happened, and nothing is booked ahead, as their Missed opportunities page counts them.</p>
      </div>
      <div class="look">
        <span class="look-lbl" id="look-lbl">Requested in the last</span>
        <div class="tabs" role="tablist" aria-labelledby="look-lbl">
          @for (l of lookbacks; track l.days) {
            <button type="button" role="tab" [class.active]="days() === l.days" [attr.aria-selected]="days() === l.days"
                    [title]="l.title" [attr.aria-busy]="busy() && days() === l.days" (click)="setDays(l.days)">
              @if (busy() && days() === l.days) { <span class="spinner" aria-hidden="true"></span> }{{ l.label }}</button>
          }
        </div>
      </div>
    </div>

    @if (error()) { <p class="notice bad" role="alert">{{ error() }} <button type="button" class="btn sm" (click)="load()">Try again</button></p> }

    @if (busy()) {
      <!-- Loading (the first time, or another period): a bar and a note, not the previous period's numbers. -->
      <div class="bar" role="progressbar" aria-label="Loading missed opportunities by doctor"><span></span></div>
      <p class="faint small loading" role="status" aria-live="polite"><span class="spinner" aria-hidden="true"></span>
        Loading requests of the last {{ lookbackLabel() }} from HIS… this can take a moment for a long period.</p>
    } @else if (data(); as d) {
      <!-- Where the requests stopped, over all doctors. A stage keeps the doctors with requests stopped there, sorted by that count. -->
      <div class="stages" role="group" aria-label="Where the requests stopped">
        <button type="button" class="stage all" [class.on]="!stage()" [attr.aria-pressed]="!stage()" (click)="pickStage(null)">
          <span class="n">{{ d.requests }}</span><span class="lbl">All missed</span>
        </button>
        @for (s of d.stages; track s.id) {
          <button type="button" class="stage" [class.on]="stage() === s.id" [attr.aria-pressed]="stage() === s.id" [disabled]="s.count === 0"
                  [title]="s.hint" (click)="pickStage(stage() === s.id ? null : s.id)">
            <span class="n">{{ s.count }}</span><span class="lbl">{{ s.label }}</span>
          </button>
        }
      </div>

      <div class="tools">
        <label class="field">Search <input type="search" [value]="query()" (input)="query.set($any($event.target).value)" placeholder="Doctor or specialty" /></label>
        <span class="faint small">
          {{ rows().length }} doctor{{ rows().length === 1 ? '' : 's' }} · {{ d.requests }} request{{ d.requests === 1 ? '' : 's' }}
          requested {{ date(d.from) }} to {{ date(d.to) }}@if (d.settings.staleDays > 0) { (at least {{ d.settings.staleDays }} days ago)} ·
          <span class="bad">{{ d.contacted.none }} never contacted</span> · Read from HIS at {{ time(d.generatedAt) }}
        </span>
      </div>
      @if (d.capped) { <p class="notice warn">Too many requests to read at once: the counts stop at the most recent ones. Pick a shorter period.</p> }

      <div class="table-wrap">
        <table class="data">
          <thead>
            <tr>
              <th><button type="button" (click)="sortBy('doctorName')">Doctor{{ arrow('doctorName') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('total')" title="Missed opportunities in all">Missed{{ arrow('total') }}</button></th>
              @for (s of d.stages; track s.id) {
                <th class="num st"><button type="button" (click)="sortBy('stage:' + s.id)" [title]="s.hint">{{ s.label }}{{ arrow('stage:' + s.id) }}</button></th>
              }
              <th class="num"><button type="button" (click)="sortBy('notContacted')" title="The OR coordinator never contacted the patient">Not contacted{{ arrow('notContacted') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('noResponse')" title="Contacted, the patient never answered">No response{{ arrow('noResponse') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('responded')" title="The patient answered">Responded{{ arrow('responded') }}</button></th>
            </tr>
          </thead>
          <tbody>
            @for (r of rows(); track r.doctorId) {
              <tr class="link" tabindex="0" role="link" [class.selected]="viewing.doctor()?.doctorId === r.doctorId"
                  [attr.aria-label]="'Open the missed opportunities of ' + r.doctorName" (click)="open(r)" (keyup.enter)="open(r)">
                <td class="doc"><strong>{{ r.doctorName }}</strong>@if (r.specialty) { <span class="faint small">{{ r.specialty }}</span> }</td>
                <td class="num total">{{ r.total }}</td>
                @for (s of d.stages; track s.id) {
                  <td class="num" [class.zero]="!r.stages[s.id]" [class.hl]="stage() === s.id">{{ r.stages[s.id] || '·' }}</td>
                }
                <td class="num" [class.bad]="r.notContacted" [class.zero]="!r.notContacted">{{ r.notContacted || '·' }}</td>
                <td class="num" [class.zero]="!r.noResponse">{{ r.noResponse || '·' }}</td>
                <td class="num" [class.zero]="!r.responded">{{ r.responded || '·' }}</td>
              </tr>
            } @empty {
              <tr><td [attr.colspan]="d.stages.length + 5" class="muted">
                @if (d.doctors.length === 0) { No missed opportunities: every surgery requested in this period went ahead or is booked. }
                @else { No doctor matches these filters. }
              </td></tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
  styles: `
    h1 { margin: 0 0 4px; }
    .head { display: flex; flex-wrap: wrap; gap: 12px; justify-content: space-between; align-items: flex-end; margin-bottom: 14px; }
    .look { display: flex; flex-direction: column; gap: 4px; }
    .look-lbl { font-size: 12.5px; color: var(--text-3); }
    .look .tabs { margin: 0; }
    .look .tabs button { display: inline-flex; align-items: center; gap: 6px; }
    .stages { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 8px; margin-bottom: 12px; }
    .stage { all: unset; box-sizing: border-box; cursor: pointer; display: flex; flex-direction: column; gap: 2px; padding: 10px 12px;
             border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface-solid); }
    .stage .n { font-size: 22px; font-weight: 700; font-variant-numeric: tabular-nums; }
    .stage .lbl { font-size: 12.5px; color: var(--text-2); }
    .stage:hover:not(:disabled) { border-color: var(--accent); }
    .stage:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .stage.on { border-color: var(--accent); background: var(--accent-soft); box-shadow: inset 0 0 0 1px var(--accent); }
    .stage:disabled { cursor: default; opacity: .5; }
    .stage.all .n { color: var(--bad); }
    .tools { display: flex; flex-wrap: wrap; gap: 8px 16px; align-items: flex-end; margin-bottom: 10px; }
    .tools .field input { min-width: 240px; }
    .small { font-size: 12.5px; }
    .bad { color: var(--bad); }
    .doc { white-space: nowrap; }
    .doc .faint { display: block; }
    /* Twelve columns: narrow number columns with their headings on two or three lines, so the table fits a laptop screen. */
    table.data th, table.data td { padding-inline: 6px; }
    table.data th.num button { white-space: normal; text-align: center; line-height: 1.2; font-size: 10.5px; letter-spacing: .02em; }
    /* Counts centred under their headings (the app's numbers are right-aligned elsewhere). */
    table.data th.num, table.data td.num { text-align: center; }
    table.data th.num { width: 1%; min-width: 52px; max-width: 78px; }
    td.total { font-weight: 700; color: var(--bad); }
    td.zero { color: var(--text-3); }
    td.hl { background: var(--accent-soft); font-weight: 700; }
    td.bad { font-weight: 600; }
    tr.link { cursor: pointer; }
    tr.link:hover td { background: var(--surface-hover); }
    tr.link:focus-visible { outline: 2px solid var(--focus); outline-offset: -2px; }
    .btn.sm { padding: 4px 10px; font-size: 12.5px; }
    /* Loading: an indeterminate bar and a note. */
    .bar { position: relative; height: 3px; margin: -6px 0 12px; overflow: hidden; border-radius: 3px; background: var(--accent-soft); }
    .bar span { position: absolute; top: 0; bottom: 0; width: 35%; border-radius: 3px; background: var(--accent); animation: slide 1.1s ease-in-out infinite; }
    .loading { display: inline-flex; align-items: center; gap: 8px; margin: 0; }
    .spinner { width: 12px; height: 12px; border-radius: 50%; border: 2px solid var(--border-strong); border-top-color: var(--accent);
               animation: spin .8s linear infinite; display: inline-block; flex: none; }
    @keyframes spin { to { transform: rotate(360deg); } }
    @keyframes slide { from { left: -35%; } to { left: 100%; } }
    @media (prefers-reduced-motion: reduce) { .spinner, .bar span { animation: none; } }
  `,
})
export class MissedDoctorsPage {
  private api = inject(Api);
  private router = inject(Router);
  private cache = inject(PageCache);
  /** An answer this young is shown without asking the server again (the list changes slowly: requests at least 14 days old). */
  private static readonly FRESH_MS = 5 * 60_000;
  viewing = inject(Viewing);

  /** Look back (days of requests), as on Missed opportunities. */
  readonly lookbacks = [
    { days: 7, label: '1W', title: 'Requested in the last 7 days, today included (however recent)' },
    { days: 30, label: '1M', title: 'Requested in the last month' },
    { days: 90, label: '3M', title: 'Requested in the last 3 months' },
    { days: 180, label: '6M', title: 'Requested in the last 6 months' },
    { days: 365, label: '1Y', title: 'Requested in the last year' },
  ];
  days = signal(7); // 1W by default
  data = signal<MissedByDoctor | null>(null);
  busy = signal(false);
  error = signal<string | null>(null);
  /** The stage that keeps the doctors with requests stopped there (null: every doctor). */
  stage = signal<string | null>(null);
  query = signal('');
  sort = signal<{ key: SortKey; desc: boolean }>({ key: 'total', desc: true });
  private seq = 0;

  /** The doctors of the stage picked and the search, sorted (ties by name). */
  rows = computed<MissedDoctorCounts[]>(() => {
    const st = this.stage(), q = this.query().trim().toLowerCase();
    const { key, desc } = this.sort();
    const value = (r: MissedDoctorCounts): number | string =>
      key === 'doctorName' ? r.doctorName.toLowerCase() : key.startsWith('stage:') ? r.stages[key.slice(6)] ?? 0 : r[key as Exclude<SortKey, 'doctorName' | `stage:${string}`>];
    return (this.data()?.doctors ?? [])
      .filter(r => (!st || (r.stages[st] ?? 0) > 0) && (!q || r.doctorName.toLowerCase().includes(q) || (r.specialty ?? '').toLowerCase().includes(q)))
      .sort((a, b) => {
        const x = value(a), y = value(b);
        const c = x < y ? -1 : x > y ? 1 : 0;
        return (desc ? -c : c) || a.doctorName.localeCompare(b.doctorName);
      });
  });

  constructor() {
    // Back on the page: the period tab, stage, search and sort it was left on.
    const v = this.cache.view<SummaryView>('missed-doctors');
    if (v) { this.days.set(v.days); this.stage.set(v.stage); this.query.set(v.query); this.sort.set(v.sort); }
    effect(() => {
      const view: SummaryView = { days: this.days(), stage: this.stage(), query: this.query(), sort: this.sort() };
      untracked(() => this.cache.keepView('missed-doctors', view));
    });
    void this.load();
  }

  setDays(n: number): void {
    if (n === this.days()) return;
    this.days.set(n);
    void this.load();
  }

  /** Kept from earlier (same period tab): shown at once, and asked for again quietly (no loader) once 5 minutes old. */
  async load(): Promise<void> {
    const seq = ++this.seq;
    const days = this.days();
    const key = `missed-doctors|${days}`;
    const kept = this.cache.get<MissedByDoctor>(key, MissedDoctorsPage.FRESH_MS);
    this.error.set(null);
    if (kept) this.show(kept.data);
    if (kept?.fresh) { this.busy.set(false); return; }
    this.busy.set(!kept);
    try {
      const d = await this.cache.fetchOnce(key, () => firstValueFrom(this.api.get<MissedByDoctor>('missed/doctors', { days })));
      if (seq === this.seq) this.show(d);
    } catch (e) { if (seq === this.seq && !kept) this.error.set(toApiError(e).message); }
    finally { if (seq === this.seq) this.busy.set(false); }
  }

  private show(d: MissedByDoctor): void {
    this.data.set(d);
    if (this.stage() && !d.stages.some(s => s.id === this.stage() && s.count > 0)) this.pickStage(null);
  }

  /** A stage keeps its doctors, most first; no stage goes back to the most missed first. */
  pickStage(id: string | null): void {
    this.stage.set(id);
    this.sort.set(id ? { key: `stage:${id}`, desc: true } : { key: 'total', desc: true });
  }

  /** A column (a stage's is "stage:<id>"): numbers most first, the name A to Z; the same column again flips it. */
  sortBy(column: string): void {
    const key = column as SortKey, s = this.sort();
    this.sort.set({ key, desc: s.key === key ? !s.desc : key !== 'doctorName' });
  }

  arrow(key: string): string {
    const s = this.sort();
    return s.key === key ? (s.desc ? ' ↓' : ' ↑') : '';
  }

  /** The doctor's own Missed opportunities page, on the same period. */
  open(r: MissedDoctorCounts): void {
    this.viewing.set({ doctorId: r.doctorId, name: r.doctorName });
    void this.router.navigate(['/missed'], { queryParams: { days: this.days() } });
  }

  time = fmtTime;
  lookbackLabel = () => ({ 7: '7 days', 30: 'month', 90: '3 months', 180: '6 months', 365: 'year' } as Record<number, string>)[this.days()] ?? `${this.days()} days`;
  /** "Mon 23 Nov", with the year when it is not this year. */
  date = (v: string | null) => {
    const y = v ? Number(v.slice(0, 4)) : NaN;
    return fmtDate(v, true) + (y && y !== new Date().getFullYear() ? ` ${y}` : '');
  };
}
