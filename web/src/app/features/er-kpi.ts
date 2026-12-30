import { Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { ErKpi, ErKpiGroup, ErKpiId, ErKpiView } from '../core/er-models';
import { PageCache } from '../core/page-cache';
import { DateRange, Period } from '../core/period';
import { BarItem, BarList } from '../shared/bar-list';
import { ER_MAX_DAYS, presetOf, PRESETS, rangeError } from '../shared/period-picker';
import { fmtDate, fmtMinutes, fmtTime, iso } from '../shared/format';
import { FewCases } from '../shared/few-cases';
import { LoadingBox } from '../shared/loading-box';
import { TimeChart, TimePoint } from '../shared/time-chart';

interface Picks { level: number | null; clinic: number | null; }
interface Kept { range: DateRange; picks: Picks; }
const DAY = 86_400_000;

/** ER Dashboard (/er-kpi): the emergency department in totals, for admins. A bar of a triage level or a clinic filters everything else, and again takes it back. */
@Component({
  selector: 'v-er-kpi',
  imports: [TimeChart, BarList, LoadingBox, FewCases],
  template: `
    @if (busy()) { <v-loading-box /> }
    <h1>ER Dashboard</h1>
    <p class="muted sub">From the ER door to the bed, by day of arrival. Select a figure to see its graph, or a triage level or clinic to filter.</p>
    <div class="top-row">
      <div class="set" role="group" aria-label="Filters">
        <label>Triage
          <select (change)="update({ level: num($any($event.target).value) })">
            <option value="" [selected]="picks().level === null">All levels</option>
            @for (l of [1, 2, 3, 4, 5]; track l) { <option [value]="l" [selected]="picks().level === l">Level {{ l }}</option> }
          </select></label>
        <label>Admitted to
          <select class="wide" (change)="update({ clinic: num($any($event.target).value) })">
            <option value="" [selected]="picks().clinic === null">Any clinic</option>
            @for (o of data()?.clinicOptions ?? []; track o.id) { <option [value]="o.id" [selected]="picks().clinic === o.id">{{ o.name }}</option> }
          </select></label>
      </div>
      <div class="set right">
        <div class="tabs" role="group" aria-label="Period">
          @for (p of presets; track p.days) { <button type="button" [class.active]="preset() === p.days" [attr.aria-pressed]="preset() === p.days" (click)="setRange(last(p.days))">{{ p.label }}</button> }
        </div>
        <div class="set" role="group" aria-label="Dates of the period">
          <label>From <input #f type="date" [value]="range().from" (change)="typed(f.value, t.value)" /></label>
          <label>To <input #t type="date" [value]="range().to" (change)="typed(f.value, t.value)" /></label>
        </div>
      </div>
    </div>
    @if (rangeError()) { <p class="notice bad" role="alert">{{ rangeError() }}</p> }
    @if (error()) { <p class="notice bad" role="alert">{{ error() }} <button type="button" class="btn" (click)="load()">Try again</button></p> }

    @if (data(); as d) {
      <p class="info faint small" role="status"><span>{{ span(d.from, d.to) }}</span><span>Read from HIS at {{ time(d.generatedAt) }}</span></p>
      <div [class.stale]="busy()" [attr.aria-busy]="busy()">
        <div class="tiles">
          @for (t of tiles(); track t.id) {
            <section class="tile" [title]="t.hint"><h2><button type="button" (click)="goTo(t.id)">{{ t.label }}</button></h2><p class="v">{{ t.value }}@if (t.few) { <v-few-cases [cases]="t.cases" [min]="d.settings.minimumCases" [percent]="t.percent" /> }</p><p class="d">{{ t.detail }}</p>
              @if (t.change) { <p class="d" [class.good]="t.good === true" [class.bad]="t.good === false">{{ t.change }}</p> }
              @if (t.target) { <p class="d">{{ t.target }}</p> }
              @if (t.note) { <p class="d faint">{{ t.note }}</p> }</section>
          }
        </div>
        <div class="charts">
          <!-- One graph for each tile, in the tiles' order: a tile leads to its own. -->
          @for (g of graphs(); track g.id) {
            <section class="card" [id]="'er-kpi-' + g.id" tabindex="-1"><h2>{{ g.title }} @if (g.sub) { <span class="faint">{{ g.sub }}</span> }</h2>
              <v-time-chart [kind]="g.kind" [label]="g.title" [unit]="g.unit" [points]="g.points" [atLeast]="g.atLeast" [max]="g.max" [target]="g.target" /></section>
          }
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
    :host { display: block; min-height: 75vh; } .small { font-size: 12.5px; } .foot { margin-top: 10px; }
    .sub { margin: 4px 0 16px; }
    .top-row { display: flex; flex-wrap: wrap; gap: 10px 16px; align-items: center; justify-content: space-between; margin-bottom: 12px; }
    .set { display: flex; flex-wrap: wrap; gap: 8px 12px; align-items: center; } .set .tabs { margin: 0; flex: none; }
    .set label { display: inline-flex; align-items: center; gap: 6px; font-size: 12.5px; font-weight: 550; color: var(--text-2); white-space: nowrap; } .set select { width: 122px; } .set select.wide { width: 136px; }
    .set.right { margin-left: auto; justify-content: flex-end; }
    @media (max-width: 640px) { .set:first-child, .set:first-child label { width: 100%; } .set:first-child label { justify-content: space-between; } .set select, .set select.wide { width: 65%; } .set.right { margin-left: 0; justify-content: flex-start; } }
    .info { display: flex; flex-wrap: wrap; gap: 2px 16px; justify-content: space-between; margin: 0 0 8px; }
    .stale { opacity: .6; }
    .tiles { display: grid; grid-template-columns: repeat(auto-fill, minmax(200px, 1fr)); gap: 12px; margin-bottom: 16px; }
    .tile { padding: 14px 16px; border: 1px solid var(--border); border-radius: var(--radius); background: var(--surface); box-shadow: var(--shadow-sm); }
    /* The whole tile is its title's button. */
    .tile { position: relative; transition: border-color var(--fast); } .tile:hover { border-color: var(--accent); }
    .tile h2 button { all: unset; cursor: pointer; } .tile h2 button::after { content: ''; position: absolute; inset: 0; border-radius: var(--radius); }
    .tile h2 button:focus-visible::after { outline: 2px solid var(--focus); outline-offset: 2px; }
    .charts .card:focus { outline: none; }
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

  readonly presets = PRESETS;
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

  preset = computed(() => presetOf(this.range()));
  setRange(r: DateRange): void { this.rangeError.set(null); this.range.set(r); this.update({}); }
  typed(from: string, to: string): void {
    const e = rangeError(from, to, ER_MAX_DAYS);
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
        few: few && k.cases > 0, cases: k.cases, percent: k.unit === 'percent',
        id: k.id, label: t.label, hint: t.hint, value: k.unit === 'count' || !few ? this.show(k) : k.cases === 0 ? '—' : k.unit === 'percent' ? `${k.count} of ${k.cases}` : 'Few cases',
        detail: k.unit === 'count' ? t.of : k.cases === 0 ? 'Not recorded in HIS' : few ? `fewer than ${min} cases` : k.unit === 'percent' ? `${k.count} of ${k.cases} ${t.of}` : `median of ${k.cases} ${t.of}`,
        change: !compare ? '' : diff === 0 ? 'Same as previous period' : `${diff > 0 ? '▲' : '▼'} ${k.unit === 'minutes' ? fmtMinutes(diff) : k.unit === 'percent' ? `${Math.abs(diff)} points` : Math.abs(diff)} on previous period`,
        good: !compare || diff === 0 || t.better === 0 ? null : diff > 0 === t.better > 0,
        target: target === undefined ? '' : `Target ${k.unit === 'minutes' ? fmtMinutes(target) : target + '%'}`,
        note: [k.missing && t.missing ? `${k.missing} ${t.missing}` : '', k.pending && t.pending ? `${k.pending} ${t.pending}` : ''].filter(Boolean).join(', '),
      };
    });
  });

  /** Each KPI over time. The scale's top is at least atLeast, so small numbers do not look large. */
  graphs = computed(() => {
    const d = this.data();
    if (!d) return [];
    const shape: Record<ErKpiId, { sub: string; atLeast: number }> = {
      arrivals: { sub: '', atLeast: 4 }, admitted: { sub: 'of finished visits', atLeast: 40 }, 'triage-time': { sub: 'median minutes', atLeast: 15 }, 'doctor-time': { sub: 'median minutes', atLeast: 30 },
      'seen-in-target': { sub: 'of the triage level', atLeast: 100 }, boarding: { sub: 'admitted patients, median minutes', atLeast: 60 }, 'stay-admitted': { sub: 'median minutes', atLeast: 60 },
      'stay-home': { sub: 'median minutes', atLeast: 60 }, unseen: { sub: 'of finished visits', atLeast: 10 }, returns: { sub: 'patients not admitted', atLeast: 20 },
      'consult-time': { sub: 'median minutes', atLeast: 30 }, 'approval-time': { sub: 'median minutes', atLeast: 30 },
    };
    return this.tiles().map(t => {
      const unit = d.kpis.find(k => k.id === t.id)!.unit;
      return { id: t.id, title: t.label, ...shape[t.id], kind: unit === 'count' ? 'columns' as const : 'line' as const, unit: unit === 'percent' ? '%' : '', max: unit === 'percent' ? 100 : null,
        target: d.settings.targets[t.id] ?? null, points: this.series(t.id) };
    });
  });

  /** A tile was picked: its graph comes into view and lights up. */
  goTo(id: ErKpiId): void {
    const card = document.getElementById(`er-kpi-${id}`);
    if (!card) return;
    const still = matchMedia('(prefers-reduced-motion: reduce)').matches;
    card.scrollIntoView({ behavior: still ? 'auto' : 'smooth', block: 'center' });
    card.focus({ preventScroll: true });
    const css = getComputedStyle(card), on = { boxShadow: `0 0 0 3px ${css.getPropertyValue('--accent')}`, backgroundColor: css.getPropertyValue('--accent-soft') };
    // Long enough to still be seen when the scroll has come from the top of the page.
    card.animate([on, { ...on, offset: .6 }, { boxShadow: css.boxShadow, backgroundColor: css.backgroundColor }], { duration: 2600, easing: 'ease-out' });
  }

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
