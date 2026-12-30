import { Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { ErKpi, ErKpiGroup, ErKpiId, ErKpiView } from '../core/er-models';
import { PageCache } from '../core/page-cache';
import { DateRange, Period } from '../core/period';
import { BarItem, BarList } from '../shared/bar-list';
import { fmtDate, fmtMinutes, fmtTime, iso } from '../shared/format';
import { TimeChart, TimePoint } from '../shared/time-chart';

interface Picks { level: number | null; clinic: number | null; }
interface Kept { range: DateRange; picks: Picks; }
const DAY = 86_400_000, MAX_DAYS = 184;

/** ER Dashboard (/er-kpi): the emergency department in totals, for admins. A bar of a triage level or a clinic filters everything else, and again takes it back. */
@Component({
  selector: 'v-er-kpi',
  imports: [TimeChart, BarList],
  template: `
    <div class="head">
      <div><h1>ER Dashboard</h1><p class="muted">From the ER door to the bed, by day of arrival. Select a triage level or a clinic to filter the figures.</p></div>
      <div class="tabs" role="group" aria-label="Period">
        @for (p of presets; track p.days) { <button type="button" [class.active]="preset() === p.days" [attr.aria-pressed]="preset() === p.days" (click)="setRange(last(p.days))">{{ p.label }}</button> }
      </div>
    </div>
    <div class="filters" role="group" aria-label="Filters">
      <label class="field">Triage level
        <select (change)="update({ level: num($any($event.target).value) })">
          <option value="" [selected]="picks().level === null">All levels</option>
          @for (l of [1, 2, 3, 4, 5]; track l) { <option [value]="l" [selected]="picks().level === l">Level {{ l }}</option> }
        </select></label>
      <label class="field">Admitted to
        <select (change)="update({ clinic: num($any($event.target).value) })">
          <option value="" [selected]="picks().clinic === null">Any clinic, or not admitted</option>
          @for (o of data()?.clinicOptions ?? []; track o.id) { <option [value]="o.id" [selected]="picks().clinic === o.id">{{ o.name }}</option> }
        </select></label>
      <div class="dates" role="group" aria-label="Dates of the period">
        <label class="field">From <input #f type="date" [value]="range().from" (change)="typed(f.value, t.value)" /></label>
        <label class="field">To <input #t type="date" [value]="range().to" (change)="typed(f.value, t.value)" /></label>
      </div>
    </div>
    @if (rangeError()) { <p class="notice bad" role="alert">{{ rangeError() }}</p> }
    @if (error()) { <p class="notice bad" role="alert">{{ error() }} <button type="button" class="btn" (click)="load()">Try again</button></p> }
    @if (busy() && !data()) { <p class="card muted" role="status"><span class="v-spin" aria-hidden="true"></span> Loading from HIS…</p> }

    @if (data(); as d) {
      <p class="faint small" role="status">{{ span(d.from, d.to) }} · read from HIS at {{ time(d.generatedAt) }}{{ busy() ? ' · loading…' : '' }}</p>
      <div [class.stale]="busy()" [attr.aria-busy]="busy()">
        <div class="tiles">
          @for (t of tiles(); track t.id) {
            <section class="tile" [title]="t.hint"><h2>{{ t.label }}</h2><p class="v">{{ t.value }}</p><p class="d">{{ t.detail }}</p>
              @if (t.change) { <p class="d" [class.good]="t.good === true" [class.bad]="t.good === false">{{ t.change }}</p> }
              @if (t.target) { <p class="d">{{ t.target }}</p> }
              @if (t.note) { <p class="d faint">{{ t.note }}</p> }</section>
          }
        </div>
        <div class="charts">
          <section class="card"><h2>Arrivals</h2><v-time-chart kind="columns" label="Arrivals over time" [points]="series('arrivals')" [atLeast]="4" /></section>
          <section class="card"><h2>Seen within target <span class="faint">of the triage level</span></h2>
            <v-time-chart label="Seen within target" unit="%" [points]="series('seen-in-target')" [atLeast]="100" [max]="100" [target]="d.settings.targets['seen-in-target'] ?? null" /></section>
          <section class="card"><h2>Decision to leaving the ER <span class="faint">admitted patients, median minutes</span></h2>
            <v-time-chart label="Decision to leaving the ER" [points]="series('boarding')" [atLeast]="60" [target]="d.settings.targets['boarding'] ?? null" /></section>
          <section class="card"><h2>Arrival to doctor <span class="faint">median minutes</span></h2>
            <v-time-chart label="Arrival to doctor" [points]="series('doctor-time')" [atLeast]="30" [target]="d.settings.targets['doctor-time'] ?? null" /></section>
          <section class="card"><h2>Arrivals by hour</h2><v-time-chart kind="columns" label="Arrivals by hour" [points]="hours()" [atLeast]="4" /></section>
          <section class="card"><h2>Arrival to doctor by hour <span class="faint">median minutes</span></h2><v-time-chart label="Arrival to doctor by hour of arrival" [points]="hours('doctor-time')" [atLeast]="30" /></section>
          <section class="card"><h2>Arrivals by triage level</h2><v-bar-list label="Arrivals by triage level" [items]="bars(d.levels, 'arrivals')" [selected]="str(picks().level)" (pick)="pickLevel($event)" /></section>
          <section class="card"><h2>Seen within target by triage level <span class="faint">{{ targets() }}</span></h2>
            <v-bar-list label="Seen within target by triage level" [items]="judged()" [selected]="str(picks().level)" (pick)="pickLevel($event)" /></section>
          <section class="card"><h2>Admissions by clinic</h2><v-bar-list label="Admissions by clinic" emptyText="No admissions in this selection" [items]="bars(d.clinics, 'arrivals')" [selected]="str(picks().clinic)" (pick)="pickClinic($event)" /></section>
          <section class="card"><h2>Decision to leaving the ER by clinic <span class="faint">median</span></h2>
            <v-bar-list label="Decision to leaving the ER by clinic" emptyText="No admissions in this selection" [items]="bars(d.clinics, 'boarding')" [selected]="str(picks().clinic)" (pick)="pickClinic($event)" /></section>
        </div>

        @for (g of tables(); track g.title) {
          <h2 class="th">{{ g.title }}</h2>
          <div class="table-wrap"><table class="data">
            <thead><tr><th>{{ g.head }}</th>@for (c of g.columns; track c.id) { <th class="num">{{ c.label }}</th> }</tr></thead>
            <tbody>@for (r of g.rows; track r.id) { <tr><td>{{ r.name }}</td>@for (c of g.columns; track c.id) { <td class="num">{{ cell(r, c.id) }}</td> }</tr> }
              @empty { <tr><td [attr.colspan]="g.columns.length + 1" class="muted">Nothing in this selection.</td></tr> }</tbody>
          </table></div>
        }
        <p class="faint small foot">Numbers in brackets are the cases behind a figure. A hollow point has fewer than {{ d.settings.minimumCases }}. A gap means HIS has nothing to measure.</p>
      </div>
    }
  `,
  styles: `
    :host { display: block; } .small { font-size: 12.5px; } .foot { margin-top: 10px; }
    .head { display: flex; flex-wrap: wrap; gap: 8px 16px; justify-content: space-between; align-items: flex-end; margin-bottom: 12px; }
    .head > div:first-child { flex: 1 1 260px; } .head .tabs { margin: 0 0 0 auto; flex: none; }
    .filters { display: flex; flex-wrap: wrap; gap: 10px 14px; align-items: flex-end; margin-bottom: 10px; } .filters select { max-width: 230px; }
    .dates { display: flex; gap: 10px 14px; margin-left: auto; }
    .stale { opacity: .6; }
    .tiles { display: grid; grid-template-columns: repeat(auto-fill, minmax(200px, 1fr)); gap: 12px; margin-bottom: 16px; }
    .tile { padding: 14px 16px; border: 1px solid var(--border); border-radius: var(--radius); background: var(--surface); box-shadow: var(--shadow-sm); }
    .tile h2 { font-size: 13px; margin: 0; color: var(--text-2); font-weight: 600; } .tile .v { font-size: 26px; line-height: 1.3; font-weight: 700; letter-spacing: -.02em; margin: 2px 0; }
    .tile .d { font-size: 12.5px; margin: 0; color: var(--text-2); } .tile .d.good { color: var(--good); } .tile .d.bad { color: var(--bad); } .tile .d.faint { color: var(--text-3); }
    .charts { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 420px), 1fr)); gap: 16px; }
    .charts .card { margin: 0; padding: 16px 18px; } .card h2 .faint { font-weight: 450; font-size: 12.5px; } .th { margin: 22px 0 10px; }
  `,
})
export class ErKpiPage {
  private api = inject(Api);
  private cache = inject(PageCache);
  private seq = 0;

  readonly presets = [{ days: 7, label: '7 days' }, { days: 30, label: '30 days' }, { days: 90, label: '3 months' }, { days: 182, label: '6 months' }];
  readonly last = (n: number) => Period.lastDays(n);
  readonly num = (v: string) => (v === '' ? null : Number(v));
  readonly str = (n: number | null) => (n === null ? null : String(n));
  readonly time = fmtTime;

  range = signal<DateRange>(Period.lastDays(30));
  picks = signal<Picks>({ level: null, clinic: null });
  data = signal<ErKpiView | null>(null);
  before = signal<ErKpi[] | null>(null);
  busy = signal(false);
  error = signal<string | null>(null);
  rangeError = signal<string | null>(null);

  constructor() {
    const kept = this.cache.view<Kept>('er-kpi');
    if (kept) { this.range.set(kept.range); this.picks.set(kept.picks); }
    void this.load();
  }

  preset = computed(() => this.presets.find(p => { const r = Period.lastDays(p.days), c = this.range(); return r.from === c.from && r.to === c.to; })?.days ?? null);
  setRange(r: DateRange): void { this.rangeError.set(null); this.range.set(r); this.update({}); }
  typed(from: string, to: string): void {
    const e = !from || !to ? 'Pick both a start and an end date.' : from > to ? 'The start date is after the end date.' : this.days({ from, to }) > MAX_DAYS ? `Pick a period of ${MAX_DAYS} days at most.` : null;
    if (e) this.rangeError.set(e); else this.setRange({ from, to });
  }
  update(p: Partial<Picks>): void {
    this.picks.set({ ...this.picks(), ...p });
    this.cache.keepView('er-kpi', { range: this.range(), picks: this.picks() } satisfies Kept);
    void this.load();
  }
  /** Id 0 is "No level": there is nothing to filter by. */
  pickLevel(id: string): void { const v = Number(id); if (v) this.update({ level: v === this.picks().level ? null : v }); }
  pickClinic(id: string): void { const v = Number(id); this.update({ clinic: v === this.picks().clinic ? null : v }); }
  private days(r: DateRange): number { return Math.round((Date.parse(r.to) - Date.parse(r.from)) / DAY) + 1; }

  async load(): Promise<void> {
    const seq = ++this.seq, range = this.range(), picks = this.picks();
    this.busy.set(true);
    this.error.set(null);
    this.before.set(null);
    try {
      const d = await this.ask(range, picks);
      if (seq !== this.seq) return;
      this.data.set(d);
    } catch (e) {
      if (seq === this.seq) { this.data.set(null); this.error.set(toApiError(e).message); }
      return;
    } finally { if (seq === this.seq) this.busy.set(false); }
    const n = this.days(range), back = (d: string) => { const x = new Date(`${d}T12:00:00`); x.setDate(x.getDate() - n); return iso(x); };
    try {
      const b = await this.ask({ from: back(range.from), to: back(range.to) }, picks);
      if (seq === this.seq) this.before.set(b.kpis);
    } catch { /* no comparison shown */ }
  }
  private async ask(range: DateRange, p: Picks): Promise<ErKpiView> {
    const params = { ...range, ...p }, key = `er-kpi|${JSON.stringify(params)}`, kept = this.cache.get<ErKpiView>(key, 60_000);
    return kept?.fresh ? kept.data : this.cache.fetchOnce(key, () => firstValueFrom(this.api.get<ErKpiView>('er/kpi', params)));
  }

  tiles = computed(() => {
    const d = this.data(), before = this.before();
    if (!d) return [];
    // better: 1 when more is better, -1 when less is, 0 when neither. pending: what the cases not counted yet are.
    const text: Record<ErKpiId, { label: string; hint: string; of: string; better: 1 | -1 | 0; missing?: string; pending?: string }> = {
      arrivals: { label: 'Arrivals', hint: 'ER visits that began in the period', of: 'ER visits', better: 0 },
      admitted: { label: 'Admitted', hint: 'Finished visits with an admission request or an admission', of: 'finished visits', better: 0, pending: 'still in the ER' },
      'triage-time': { label: 'Arrival to triage', hint: 'Median minutes from arrival to the first triage scoring', of: 'visits', better: -1, missing: 'without a triage time' },
      'doctor-time': { label: 'Arrival to doctor', hint: 'Median minutes from arrival to the first contact with a doctor', of: 'visits', better: -1 },
      'seen-in-target': { label: 'Seen within target', hint: 'Patients seen by a doctor within the target of their triage level', of: 'visits', better: 1, missing: 'without a triage level' },
      boarding: { label: 'Decision to leaving the ER', hint: 'Admitted patients: median time from the admission request to arrival on the ward or in the OR', of: 'admitted patients', better: -1, missing: 'without both times', pending: 'still in the ER' },
      'stay-admitted': { label: 'ER stay, admitted', hint: 'Median time in the ER of patients who were admitted', of: 'patients', better: -1, missing: 'without a leaving time', pending: 'still in the ER' },
      'stay-home': { label: 'ER stay, not admitted', hint: 'Median time in the ER of patients seen and not admitted', of: 'patients', better: -1, missing: 'without a leaving time' },
      unseen: { label: 'Left without being seen', hint: 'Finished visits with no doctor contact, no admission and no disposition in HIS', of: 'finished visits', better: -1, pending: 'still in the ER' },
      returns: { label: `Back within ${d.settings.returnHours} hours`, hint: `Patients not admitted who came back to the ER within ${d.settings.returnHours} hours of leaving`, of: 'visits', better: -1, pending: `still within ${d.settings.returnHours} hours` },
      'consult-time': { label: 'Consult answered', hint: 'Median time from asking for a consult to its answer', of: 'consults', better: -1, missing: 'without an answer time', pending: 'waiting for an answer' },
      'approval-time': { label: 'Insurance approval', hint: 'Median time from the decision to admit to the insurer’s approval', of: 'admissions', better: -1, missing: 'without an approval time', pending: 'not approved' },
    };
    const min = d.settings.minimumCases;
    return d.kpis.map(k => {
      const t = text[k.id], few = k.unit !== 'count' && k.cases < min, b = before?.find(x => x.id === k.id), target = d.settings.targets[k.id];
      // Returns can still rise while their hours run: not compared until then.
      const compare = !few && k.value !== null && !!b && b.value !== null && (k.unit === 'count' || b.cases >= min) && !(k.id === 'returns' && k.pending);
      const diff = compare ? Math.round((k.value! - b!.value!) * 10) / 10 : 0;
      return {
        id: k.id, label: t.label, hint: t.hint, value: k.unit === 'count' || !few ? this.show(k) : k.cases === 0 ? '—' : k.unit === 'percent' ? `${k.count} of ${k.cases}` : 'Few cases',
        detail: k.unit === 'count' ? t.of : k.cases === 0 ? 'Not recorded in HIS' : few ? `fewer than ${min} cases` : k.unit === 'percent' ? `${k.count} of ${k.cases} ${t.of}` : `median of ${k.cases} ${t.of}`,
        change: !compare ? '' : diff === 0 ? 'Same as previous period' : `${diff > 0 ? '▲' : '▼'} ${k.unit === 'minutes' ? fmtMinutes(diff) : k.unit === 'percent' ? `${Math.abs(diff)} points` : Math.abs(diff)} on previous period`,
        good: !compare || diff === 0 || t.better === 0 ? null : diff > 0 === t.better > 0,
        target: target === undefined ? '' : `Target ${k.unit === 'minutes' ? fmtMinutes(target) : target + '%'}`,
        note: [k.missing && t.missing ? `${k.missing} ${t.missing}` : '', k.pending && t.pending ? `${k.pending} ${t.pending}` : ''].filter(Boolean).join(', '),
      };
    });
  });

  private kpi(g: { kpis: ErKpi[] }, id: ErKpiId): ErKpi | undefined { return g.kpis.find(k => k.id === id); }
  private show(k: ErKpi): string { return k.value === null ? '—' : k.unit === 'percent' ? `${k.value}%` : k.unit === 'minutes' ? fmtMinutes(k.value) : String(k.value); }
  private note(k: ErKpi): string | undefined { return k.unit === 'count' || !k.cases ? undefined : k.unit === 'percent' ? `${k.count} of ${k.cases}` : `${k.cases} cases`; }
  private point(g: { kpis: ErKpi[] } | undefined, id: ErKpiId, key: string, label: string, axis: string): TimePoint {
    const k = g && this.kpi(g, id);
    if (!k) return { id: key, label, axis, value: id === 'arrivals' ? 0 : null, text: id === 'arrivals' ? '0' : 'Nothing to measure' };
    return { id: key, label, axis, value: k.value, text: k.value === null ? 'Nothing to measure' : this.show(k), note: this.note(k), few: k.unit !== 'count' && k.cases < this.data()!.settings.minimumCases };
  }
  series(id: ErKpiId): TimePoint[] { return (this.data()?.trend ?? []).map(s => this.point(s, id, s.from, this.span(s.from, s.to), fmtDate(s.from + 'T00:00:00'))); }
  /** All 24 hours, also those nobody came in. */
  hours(id: ErKpiId = 'arrivals'): TimePoint[] {
    return Array.from({ length: 24 }, (_, h) => { const n = `${String(h).padStart(2, '0')}:00`; return this.point(this.data()?.hours.find(g => g.id === h), id, n, `Arrived from ${n}`, n); });
  }
  bars(groups: ErKpiGroup[], id: ErKpiId): BarItem[] { return groups.map(g => { const k = this.kpi(g, id)!; return { id: String(g.id), name: g.name, value: k.value, text: this.show(k), note: this.note(k) }; }); }
  judged = computed(() => this.bars((this.data()?.levels ?? []).filter(g => g.id !== 0), 'seen-in-target'));
  targets = computed(() => Object.values(this.data()?.settings.doctorMinutes ?? {}).join(', ') + ' min');

  tables = computed(() => {
    const d = this.data();
    if (!d) return [];
    const c = (id: ErKpiId, label: string) => ({ id, label });
    return [
      { title: 'By triage level', head: 'Level', rows: d.levels, columns: [c('arrivals', 'Arrivals'), c('triage-time', 'To triage'), c('doctor-time', 'To doctor'), c('seen-in-target', 'In target'), c('admitted', 'Admitted'), c('stay-home', 'Stay, not admitted'), c('unseen', 'Left unseen'), c('returns', 'Returns')] },
      { title: 'By clinic admitted to', head: 'Clinic', rows: d.clinics, columns: [c('arrivals', 'Admissions'), c('boarding', 'Decision to leaving'), c('stay-admitted', 'ER stay'), c('approval-time', 'Insurance approval')] },
      { title: 'By insurer of admitted patients', head: 'Insurer', rows: d.insurers, columns: [c('arrivals', 'Admissions'), c('approval-time', 'Insurance approval'), c('boarding', 'Decision to leaving')] },
      { title: 'By weekday of arrival', head: 'Weekday', rows: d.weekdays, columns: [c('arrivals', 'Arrivals'), c('doctor-time', 'To doctor'), c('seen-in-target', 'In target'), c('boarding', 'Decision to leaving')] },
      { title: 'Consults by clinic asked', head: 'Clinic', rows: d.consults, columns: [c('consult-time', 'Time to answer')] },
    ];
  });
  cell(g: ErKpiGroup, id: ErKpiId): string { const k = this.kpi(g, id)!; return k.unit === 'count' ? this.show(k) : k.value === null ? '—' : `${this.show(k)} (${k.unit === 'percent' ? `${k.count} of ${k.cases}` : k.cases})`; }

  span(from: string, to: string): string { const day = (d: string) => fmtDate(d + 'T00:00:00') + (d.startsWith(String(new Date().getFullYear())) ? '' : ` ${d.slice(0, 4)}`); return from === to ? day(from) : `${day(from)} to ${day(to)}`; }
}
