import { Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api, Params } from '../core/api';
import { toApiError } from '../core/auth';
import { Kpi, KpiGroup, KpiId, ManagementView, MixId } from '../core/models';
import { PageCache } from '../core/page-cache';
import { DateRange, Period } from '../core/period';
import { BarItem, BarList } from '../shared/bar-list';
import { fmtDate, fmtTime, iso } from '../shared/format';
import { FewCases } from '../shared/few-cases';
import { TimeChart, TimePoint } from '../shared/time-chart';

interface Picks extends Record<MixId, string | null> { theatre: number | null; specialty: number | null; priority: '' | 'planned' | 'emergency'; reason: string | null; step: string | null; weekday: number | null; }
interface Kept { range: DateRange; picks: Picks; }
interface Tile { few: boolean; cases: number; percent: boolean; id: KpiId; label: string; hint: string; value: string; detail: string; missing: string; excluded: string; pending: string; change: string; good: boolean | null; target: string; }

const NONE: Picks = { theatre: null, specialty: null, priority: '', reason: null, step: null, weekday: null, payer: null, procedure: null, surgeon: null, anaesthesia: null, asa: null, insurer: null, hour: null, age: null, gender: null };
const MIXES: Record<MixId, { title: string; note: string; chip?: string }> = {
  payer: { title: 'Insured or cash', note: 'surgeries done' },
  insurer: { title: 'Top insurers', note: 'the ten with the most insured surgeries' },
  procedure: { title: 'Top procedures', note: 'the ten most common; a surgery can have several' },
  surgeon: { title: 'Top surgeons', note: 'the ten with the most surgeries' },
  anaesthesia: { title: 'Anaesthesia type', note: 'surgeries done' },
  asa: { title: 'Patient risk', note: 'ASA grade, 1 is the lowest' },
  hour: { title: 'Surgeries by start hour', note: 'actual start', chip: 'Started from ' },
  age: { title: 'Patient age', note: 'on the day of surgery', chip: 'Age: ' },
  gender: { title: 'Patient gender', note: 'surgeries done' },
};
const DAY = 86_400_000;
const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

/**
 * KPI Dashboard (/or-kpi-dashboard): the hospital's OR performance and safety in totals, for admins. A click on any graph filters the counts and the other graphs; the
 * same click again takes it back. HIS is read once per period: the server works the filters out on what it kept.
 */
@Component({
  selector: 'v-management',
  imports: [TimeChart, BarList, FewCases],
  template: `
    @if (busy()) {
      <div class="loading" role="status"><span class="card"><span class="v-spin" aria-hidden="true"></span> Loading from HIS…</span></div>
    }
    <div class="head">
      <h1>KPI Dashboard</h1>
      <div class="when">
        <div class="tabs" role="group" aria-label="Period">
          @for (p of presets; track p.days) {
            <button type="button" [class.active]="preset() === p.days" [attr.aria-pressed]="preset() === p.days" (click)="setRange(lastDays(p.days))">{{ p.label }}</button>
          }
        </div>
        <div class="dates" role="group" aria-label="Dates of the period">
          <label>From <input #f type="date" [value]="range().from" (change)="typed(f.value, t.value)" /></label>
          <label>To <input #t type="date" [value]="range().to" (change)="typed(f.value, t.value)" /></label>
        </div>
      </div>
    </div>

    <p class="muted lead">OR performance and safety across the hospital. Select a count to go to its graph, or any bar or point to filter the counts and the other graphs.</p>
    <div class="filters" role="group" aria-label="Filters">
      <label class="field">Theatre
        <select (change)="pickTheatre($any($event.target).value, true)">
          <option value="" [selected]="picks().theatre === null">All theatres</option>
          @for (o of data()?.theatreOptions ?? []; track o.id) { <option [value]="o.id" [selected]="picks().theatre === o.id">{{ o.name }}</option> }
        </select></label>
      <label class="field">Specialty
        <select (change)="pickSpecialty($any($event.target).value, true)">
          <option value="" [selected]="picks().specialty === null">All specialties</option>
          @for (o of data()?.specialtyOptions ?? []; track o.id) { <option [value]="o.id" [selected]="picks().specialty === o.id">{{ o.name }}</option> }
        </select></label>
      <label class="field">Priority
        <select (change)="update({ priority: $any($event.target).value })">
          <option value="" [selected]="picks().priority === ''">Planned and emergency</option>
          <option value="planned" [selected]="picks().priority === 'planned'">Planned</option>
          <option value="emergency" [selected]="picks().priority === 'emergency'">Emergency</option>
        </select></label>
    </div>
    @if (rangeError()) { <p class="notice bad" role="alert">{{ rangeError() }}</p> }

    @if (error()) { <p class="notice bad" role="alert">{{ error() }} <button type="button" class="btn sm" (click)="load()">Try again</button></p> }

    @if (data(); as d) {
      <div class="picked" role="status" aria-live="polite">
        @if (chips().length) {
          <span class="muted">Showing</span>
          @for (c of chips(); track c.key) {
            <button type="button" class="pick" (click)="update(c.clear)" [attr.aria-label]="'Remove filter: ' + c.label">{{ c.label }} <span aria-hidden="true">×</span></button>
          }
          <button type="button" class="btn ghost" (click)="clear()">Clear all</button>
          @if (picks().reason) { <span class="faint small">The reason narrows the cancellation figures only.</span> }
        } @else { <span class="faint small">Whole hospital, {{ span(d.from, d.to) }}</span> }
        <span class="faint small read">Read from HIS at {{ time(d.generatedAt) }}</span>
      </div>

      <div [class.stale]="busy()" [attr.aria-busy]="busy()">
        <div class="tiles">
          @for (t of tiles(); track t.id) {
            <section class="tile" [title]="t.hint">
              <h2><button type="button" (click)="goTo(t.id)">{{ t.label }}</button></h2>
              <p class="v">{{ t.value }}@if (t.few) { <v-few-cases [cases]="t.cases" [min]="d.settings.minimumCases" [percent]="t.percent" /> }</p>
              <p class="d">{{ t.detail }}</p>
              @if (t.change) { <p class="d" [class.good]="t.good === true" [class.bad]="t.good === false">{{ t.change }}</p> }
              @if (t.target) { <p class="d">{{ t.target }}</p> }
              @if (t.excluded) { <p class="d">{{ t.excluded }}</p> }
              @if (t.pending) { <p class="d faint">{{ t.pending }}</p> }
              @if (t.missing) { <p class="d faint">{{ t.missing }}</p> }
            </section>
          }
        </div>

        <div class="charts">
          <section class="card" id="kpi-completed" tabindex="-1"><h2>Completed surgeries</h2>
            <v-time-chart kind="columns" label="Completed surgeries over time" [points]="series('completed')" [atLeast]="4" [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-cancelled" tabindex="-1"><h2>Cancellation rate</h2>
            <v-time-chart label="Cancellation rate" unit="%" [dots]="false" [points]="series('cancelled')" [atLeast]="20" [max]="100" [target]="d.settings.targets['cancelled'] ?? null"
                          [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card"><h2>Cancellations by reason</h2>
            <v-bar-list label="Cancellations by reason" emptyText="No cancellations in this selection" [items]="reasons()" [selected]="picks().reason" (pick)="pickReason($event)" /></section>
          <section class="card"><h2>Completed surgeries by theatre</h2>
            <v-bar-list label="Completed surgeries by theatre" emptyText="Nothing to show for this selection" [items]="nonZero(bars(d.theatres, 'completed'))" [selected]="str(picks().theatre)" (pick)="pickTheatre($event)" /></section>
          <section class="card"><h2>Completed surgeries by specialty</h2>
            <v-bar-list label="Completed surgeries by specialty" emptyText="Nothing to show for this selection" [items]="nonZero(bars(d.specialties, 'completed'))" [selected]="str(picks().specialty)" (pick)="pickSpecialty($event)" /></section>
          <section class="card" id="kpi-overrun" tabindex="-1"><h2>Actual against booked time <span class="faint">average minutes over or under</span></h2>
            <v-bar-list label="Actual against booked time by specialty" emptyText="Nothing to show for this selection" [items]="nonZero(bars(d.specialties, 'overrun'))" [selected]="str(picks().specialty)" (pick)="pickSpecialty($event)" /></section>
          <section class="card" id="kpi-wait" tabindex="-1"><h2>Wait from request to surgery <span class="faint">median days</span></h2>
            <v-time-chart label="Wait from request to surgery" [points]="series('wait')" [atLeast]="4" [target]="d.settings.targets['wait'] ?? null" [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-antibiotic" tabindex="-1"><h2>Antibiotic on time <span class="faint">within {{ d.settings.antibioticWindowMinutes }} min before incision</span></h2>
            <v-time-chart label="Antibiotic on time" unit="%" [points]="series('antibiotic')" [atLeast]="100" [max]="100" [target]="d.settings.targets['antibiotic'] ?? null"
                          [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-same-day-cancelled" tabindex="-1"><h2>Same-day cancellations <span class="faint">of all reservations</span></h2>
            <v-time-chart label="Same-day cancellations" unit="%" [points]="series('same-day-cancelled')" [atLeast]="20" [max]="100" [target]="d.settings.targets['same-day-cancelled'] ?? null"
                          [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-stay" tabindex="-1"><h2>Stay after surgery <span class="faint">median days</span></h2>
            <v-bar-list label="Stay after surgery by specialty" emptyText="Nothing to show for this selection" [items]="nonZero(bars(d.specialties, 'stay'))" [selected]="str(picks().specialty)" (pick)="pickSpecialty($event)" /></section>
          <section class="card"><h2>Surgery hours by theatre <span class="faint">actual start to end</span></h2>
            <v-bar-list label="Surgery hours by theatre" emptyText="Nothing to show for this selection" [items]="nonZero(bars(d.theatres, 'hours'))" [selected]="str(picks().theatre)" (pick)="pickTheatre($event)" /></section>
          <section class="card" id="kpi-readmission" tabindex="-1"><h2>Readmission <span class="faint">within {{ d.settings.followUpDays }} days of discharge</span></h2>
            <v-bar-list label="Readmission by specialty" [emptyText]="none('readmission', 'No readmissions in this selection')" [items]="nonZero(bars(d.specialties, 'readmission'))" [selected]="str(picks().specialty)" (pick)="pickSpecialty($event)" /></section>
          <section class="card" id="kpi-emergency" tabindex="-1"><h2>Emergency share <span class="faint">of surgeries done</span></h2>
            <v-time-chart label="Emergency share" unit="%" [atLeast]="20" [max]="100" [points]="series('emergency')" [target]="d.settings.targets['emergency'] ?? null" [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-out-of-hours" tabindex="-1"><h2>Out-of-hours surgeries <span class="faint">outside {{ d.settings.normalHours }}{{ d.settings.weekend ? ', or at the weekend' : '' }}</span></h2>
            <v-time-chart label="Out-of-hours surgeries" unit="%" [atLeast]="20" [max]="100" [points]="series('out-of-hours')" [target]="d.settings.targets['out-of-hours'] ?? null" [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-report-on-time" tabindex="-1"><h2>Operative report on time <span class="faint">within {{ d.settings.reportHours }} hours</span></h2>
            <v-time-chart label="Operative report on time" unit="%" [atLeast]="100" [max]="100" [points]="series('report-on-time')" [target]="d.settings.targets['report-on-time'] ?? null" [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-blood-loss" tabindex="-1"><h2>Blood loss <span class="faint">median ml</span></h2>
            <v-bar-list label="Blood loss by specialty" emptyText="Nothing to show for this selection" [items]="nonZero(bars(d.specialties, 'blood-loss'))" [selected]="str(picks().specialty)" (pick)="pickSpecialty($event)" /></section>
          <section class="card" id="kpi-infection" tabindex="-1"><h2>Surgical site infection <span class="faint">of surgeries with an answer on the form</span></h2>
            <v-bar-list label="Surgical site infection by specialty" [emptyText]="none('infection', 'No infections recorded in this selection')" [items]="nonZero(bars(d.specialties, 'infection'))" [selected]="str(picks().specialty)" (pick)="pickSpecialty($event)" /></section>
          <section class="card" id="kpi-day-case" tabindex="-1"><h2>Day cases <span class="faint">home on the day of admission</span></h2>
            <v-bar-list label="Day cases by specialty" [emptyText]="none('day-case', 'No day cases in this selection')" [items]="nonZero(bars(d.specialties, 'day-case'))" [selected]="str(picks().specialty)" (pick)="pickSpecialty($event)" /></section>
          <section class="card" id="kpi-pre-assessed" tabindex="-1"><h2>Anaesthesia check in advance <span class="faint">at least a day before, without emergencies</span></h2>
            <v-time-chart label="Anaesthesia check in advance" unit="%" [atLeast]="100" [max]="100" [points]="series('pre-assessed')" [target]="d.settings.targets['pre-assessed'] ?? null" [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-contacted" tabindex="-1"><h2>Patients contacted before surgery <span class="faint">by an OR coordinator</span></h2>
            <v-time-chart label="Patients contacted before surgery" unit="%" [atLeast]="100" [max]="100" [points]="series('contacted')" [target]="d.settings.targets['contacted'] ?? null" [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-summary-on-time" tabindex="-1"><h2>Discharge summary on time <span class="faint">within {{ d.settings.reportHours }} hours of discharge</span></h2>
            <v-time-chart label="Discharge summary on time" unit="%" [atLeast]="100" [max]="100" [points]="series('summary-on-time')" [target]="d.settings.targets['summary-on-time'] ?? null" [selected]="picks().step" (pick)="pickStep($event)" /></section>
          <section class="card" id="kpi-anaesthesia-lead" tabindex="-1"><h2>Anaesthesia to first cut <span class="faint">median minutes</span></h2>
            <v-bar-list label="Anaesthesia to first cut by specialty" [emptyText]="none('anaesthesia-lead', 'Nothing to show for this selection')" [items]="nonZero(bars(d.specialties, 'anaesthesia-lead'))" [selected]="str(picks().specialty)" (pick)="pickSpecialty($event)" /></section>
          @for (m of mixes(); track m.id) {
            <section class="card"><h2>{{ m.title }} <span class="faint">{{ m.note }}</span></h2>
              <v-bar-list [label]="m.title" emptyText="Nothing to show for this selection" [items]="m.items" [selected]="picks()[m.id]" (pick)="pickMix(m.id, $event)" /></section>
          }
          <section class="card"><h2>Completed surgeries by weekday</h2>
            <v-bar-list label="Completed surgeries by weekday" [items]="bars(d.weekdays, 'completed')" [selected]="str(picks().weekday)" (pick)="pickWeekday($event)" /></section>
        </div>
        <p class="faint small">A hollow point has fewer than {{ d.settings.minimumCases }} cases behind it. A gap means HIS has nothing to measure.</p>

        <h2 class="th">By specialty</h2>
        <div class="table-wrap"><table class="data">
          <thead><tr><th>Specialty</th>@for (c of columns; track c.id) { <th class="num">{{ c.label }}</th> }</tr></thead>
          <tbody>
            @for (g of d.specialties; track g.id) {
              <tr [class.sel]="picks().specialty === g.id"><td><button type="button" class="link" [attr.aria-pressed]="picks().specialty === g.id" (click)="pickSpecialty('' + g.id)">{{ g.name }}</button></td>
                @for (c of columns; track c.id) { <td class="num">{{ cell(g.kpis, c.id) }}</td> }</tr>
            } @empty { <tr><td [attr.colspan]="columns.length + 1" class="muted">No reservations in this selection.</td></tr> }
          </tbody>
        </table></div>

        <details><summary>Figures over time as a table</summary>
          <div class="table-wrap"><table class="data">
            <thead><tr><th>Dates</th>@for (c of columns; track c.id) { <th class="num">{{ c.label }}</th> }</tr></thead>
            <tbody>@for (s of d.trend; track s.from) { <tr><td class="nowrap">{{ span(s.from, s.to) }}</td>@for (c of columns; track c.id) { <td class="num">{{ cell(s.kpis, c.id) }}</td> }</tr> }</tbody>
          </table></div>
        </details>
      </div>
    }
  `,
  styles: `
    /* The loader stays in the middle of the screen, over the figures of the last choice, wherever the page is scrolled to. */
    :host { display: block; min-height: 75vh; }
    .loading { position: sticky; top: calc(50vh + 28px); z-index: 20; height: 0; display: flex; justify-content: center; pointer-events: none; animation: loading-in .15s .15s both; }
    .loading .card { flex: none; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 12px; width: 180px; height: 116px; margin: -58px 0 0; padding: 0;
                     font-size: 13.5px; color: var(--text-2); background: var(--surface-raised); box-shadow: var(--shadow); }
    .loading .v-spin { width: 32px; height: 32px; border-width: 3px; }
    @keyframes loading-in { from { opacity: 0; } }
    @media (prefers-reduced-motion: reduce) { .loading .v-spin { animation-duration: 2.4s; } }
    .head { display: flex; flex-wrap: wrap; gap: 8px 16px; justify-content: space-between; align-items: center; } .head h1 { margin: 0; } .lead { margin: 6px 0 14px; }
    .small { font-size: 12.5px; }
    .filters { display: flex; flex-wrap: wrap; gap: 10px 14px; align-items: flex-end; margin-bottom: 10px; }
    /* The period is on the right at every width, also when it wraps to a line of its own. */
    .when { display: flex; flex-wrap: wrap; gap: 8px 14px; align-items: center; justify-content: flex-end; margin-left: auto; } .when .tabs { margin: 0; flex: none; }
    .dates { display: flex; flex-wrap: wrap; gap: 8px 12px; } .dates label { display: inline-flex; align-items: center; gap: 6px; font-size: 12.5px; font-weight: 550; color: var(--text-2); } .read { margin-left: auto; }
    .filters select { max-width: 210px; }
    .picked { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; min-height: 36px; margin-bottom: 10px; }
    .pick { all: unset; cursor: pointer; padding: 4px 11px; border-radius: 999px; font-size: 13px; font-weight: 600; background: var(--accent-soft); color: var(--accent-strong); }
    .pick:hover { text-decoration: line-through; } .pick:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .stale { opacity: .6; transition: opacity var(--fast) .15s; }
    .tiles { display: grid; grid-template-columns: repeat(6, minmax(0, 1fr)); gap: 12px; margin-bottom: 16px; }
    /* Eighteen tiles: three rows of six; in pairs when narrow. */
    @media (max-width: 1180px) { .tiles { grid-template-columns: repeat(3, minmax(0, 1fr)); } }
    @media (max-width: 900px) { .tiles { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
    .tile { padding: 14px 16px; border: 1px solid var(--border); border-radius: var(--radius); background: var(--surface); box-shadow: var(--shadow-sm); }
    .tile h2 { font-size: 13px; margin: 0; color: var(--text-2); font-weight: 600; }
    /* The whole tile leads to its graph. */
    .tile { position: relative; transition: border-color var(--fast); } .tile:hover { border-color: var(--accent); }
    .tile h2 button { all: unset; cursor: pointer; } .tile h2 button::after { content: ''; position: absolute; inset: 0; border-radius: var(--radius); }
    .tile h2 button:focus-visible::after { outline: 2px solid var(--focus); outline-offset: 2px; }
    .charts .card:focus { outline: none; }
    .tile .v { font-size: 26px; line-height: 1.3; font-weight: 700; letter-spacing: -.02em; margin: 2px 0; }
    .tile .d { font-size: 12.5px; margin: 0; color: var(--text-2); } .tile .d.good { color: var(--good); } .tile .d.bad { color: var(--bad); } .tile .d.faint { color: var(--text-3); }
    .charts { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 420px), 1fr)); gap: 16px; margin-bottom: 8px; }
    @media (min-width: 1100px) { .charts { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
    .charts .card { margin: 0; padding: 16px 18px; } .card h2 .faint { font-weight: 450; font-size: 12.5px; }
    .th { margin: 20px 0 10px; }
    .link { all: unset; cursor: pointer; color: var(--accent-strong); font-weight: 600; } .link:hover { text-decoration: underline; } .link:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    tr.sel td { background: var(--accent-soft); } .nowrap { white-space: nowrap; }
    details { margin-top: 16px; } summary { margin-bottom: 10px; color: var(--text-2); font-weight: 600; }
  `,
})
export class ManagementPage {
  private api = inject(Api);
  private cache = inject(PageCache);

  readonly presets = [{ days: 30, label: '30 days' }, { days: 90, label: '3 months' }, { days: 182, label: '6 months' }, { days: 365, label: '1 year' }];
  readonly columns: { id: KpiId; label: string }[] = [
    { id: 'completed', label: 'Completed' }, { id: 'cancelled', label: 'Cancelled' },
    { id: 'overrun', label: 'Over booked time' }, { id: 'wait', label: 'Median wait' }, { id: 'emergency', label: 'Emergency' },
    { id: 'antibiotic', label: 'Antibiotic on time' },
    { id: 'same-day-cancelled', label: 'Same-day cancelled' }, { id: 'stay', label: 'Median stay' },
    { id: 'readmission', label: 'Readmission' },
    { id: 'out-of-hours', label: 'Out of hours' },
    { id: 'report-on-time', label: 'Report on time' }, { id: 'infection', label: 'Infection' }, { id: 'blood-loss', label: 'Median blood loss' },
    { id: 'pre-assessed', label: 'Checked in advance' }, { id: 'contacted', label: 'Contacted' },
    { id: 'day-case', label: 'Day cases' }, { id: 'summary-on-time', label: 'Summary on time' }, { id: 'anaesthesia-lead', label: 'Anaesthesia to first cut' },
  ];
  readonly lastDays = (n: number) => Period.lastDays(n);

  range = signal<DateRange>(Period.lastDays(30));
  picks = signal<Picks>(NONE);
  data = signal<ManagementView | null>(null);
  /** The KPIs of the period before, same length and filters; null while loading, or when it does not apply (one step picked). */
  before = signal<Kpi[] | null>(null);
  busy = signal(false);
  error = signal<string | null>(null);
  rangeError = signal<string | null>(null);
  private seq = 0;

  constructor() {
    const kept = this.cache.view<Kept>('management');
    if (kept) { this.range.set(kept.range); this.picks.set(kept.picks); }
    void this.load();
  }

  preset = computed(() => this.presets.find(p => { const r = Period.lastDays(p.days), c = this.range(); return r.from === c.from && r.to === c.to; })?.days ?? null);

  setRange(r: DateRange): void {
    this.rangeError.set(null);
    this.range.set(r);
    this.update({ step: null });
  }

  typed(from: string, to: string): void {
    const error = !from || !to ? 'Pick both a start and an end date.' : from > to ? 'The start date is after the end date.'
      : (Date.parse(to) - Date.parse(from)) / DAY > 366 ? 'Pick a period of one year at most.' : null;
    if (error) this.rangeError.set(error); else this.setRange({ from, to });
  }

  update(p: Partial<Picks>): void {
    this.picks.set({ ...this.picks(), ...p });
    this.cache.keepView('management', { range: this.range(), picks: this.picks() } satisfies Kept);
    void this.load();
  }
  clear(): void { this.update(NONE); }

  /** A click on a graph picks its item, and on the picked one takes it back; the lists above always set what they say. */
  pickTheatre(id: string, set = false): void { const v = id === '' ? null : Number(id); this.update({ theatre: !set && v === this.picks().theatre ? null : v }); }
  pickSpecialty(id: string, set = false): void { const v = id === '' ? null : Number(id); this.update({ specialty: !set && v === this.picks().specialty ? null : v }); }
  pickReason(id: string): void { this.update({ reason: id === this.picks().reason ? null : id }); }
  pickWeekday(id: string): void { this.update({ weekday: Number(id) === this.picks().weekday ? null : Number(id) }); }
  pickMix(mix: MixId, id: string): void { this.update({ [mix]: id === this.picks()[mix] ? null : id }); }
  pickStep(id: string): void { this.update({ step: id === this.picks().step ? null : id }); }

  /** From a tile to its graph, which lights up for a moment. */
  goTo(id: KpiId): void {
    const card = document.getElementById(`kpi-${id}`);
    if (!card) return;
    const still = matchMedia('(prefers-reduced-motion: reduce)').matches;
    card.scrollIntoView({ behavior: still ? 'auto' : 'smooth', block: 'center' });
    card.focus({ preventScroll: true });
    const css = getComputedStyle(card), on = { boxShadow: `0 0 0 3px ${css.getPropertyValue('--accent')}`, backgroundColor: css.getPropertyValue('--accent-soft') };
    // Long enough to still be seen when the scroll has come from the top of the page.
    card.animate([on, { ...on, offset: .6 }, { boxShadow: css.boxShadow, backgroundColor: css.backgroundColor }], { duration: 2600, easing: 'ease-out' });
  }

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
      // The figures shown belong to another choice: better none than the wrong ones.
      if (seq === this.seq) { this.data.set(null); this.error.set(toApiError(e).message); }
      return;
    } finally { if (seq === this.seq) this.busy.set(false); }
    if (picks.step) return;
    // The comparison comes after, so it never holds up the page; without it the tiles still stand.
    const days = Math.round((Date.parse(range.to) - Date.parse(range.from)) / DAY) + 1;
    const back = (d: string) => { const x = new Date(`${d}T12:00:00`); x.setDate(x.getDate() - days); return iso(x); };
    try {
      const b = await this.ask({ from: back(range.from), to: back(range.to) }, picks);
      if (seq === this.seq) this.before.set(b.kpis);
    } catch { /* no comparison shown */ }
  }

  private async ask(range: DateRange, p: Picks): Promise<ManagementView> {
    const params: Params = { ...range, ...p };
    const key = `management|${JSON.stringify(params)}`;
    const kept = this.cache.get<ManagementView>(key, 60_000);
    return kept?.fresh ? kept.data : this.cache.fetchOnce(key, () => firstValueFrom(this.api.get<ManagementView>('management', params)));
  }

  chips = computed(() => {
    const p = this.picks(), d = this.data(), list: { key: string; label: string; clear: Partial<Picks> }[] = [];
    if (!d) return list;
    const name = (o: { id: number; name: string }[], id: number) => o.find(x => x.id === id)?.name ?? `No. ${id}`;
    const step = d.trend.find(s => s.from === p.step);
    if (step) list.push({ key: 'step', label: this.span(step.from, step.to), clear: { step: null } });
    if (p.theatre !== null) list.push({ key: 'theatre', label: name(d.theatreOptions, p.theatre), clear: { theatre: null } });
    if (p.specialty !== null) list.push({ key: 'specialty', label: name(d.specialtyOptions, p.specialty), clear: { specialty: null } });
    if (p.weekday !== null) list.push({ key: 'weekday', label: `${WEEKDAYS[p.weekday]}s`, clear: { weekday: null } });
    for (const m of d.mixes) if (p[m.id] !== null) list.push({ key: m.id, label: this.mixChip(m.id, m.items.find(i => i.id === p[m.id])?.name), clear: { [m.id]: null } });
    if (p.priority) list.push({ key: 'priority', label: p.priority === 'planned' ? 'Planned' : 'Emergency', clear: { priority: '' } });
    if (p.reason) list.push({ key: 'reason', label: `Cancelled: ${d.reasons.find(r => r.id === p.reason)?.name ?? 'reason not in this selection'}`, clear: { reason: null } });
    return list;
  });

  private mixChip(id: MixId, name: string | undefined): string {
    const m = MIXES[id];
    return name === undefined ? `${m.title}: none in this selection` : name === 'Not recorded' ? `${m.title}: not recorded` : (m.chip ?? '') + name;
  }

  tiles = computed<Tile[]>(() => {
    const d = this.data();
    if (!d) return [];
    const min = d.settings.minimumCases, before = this.before();
    const text: Partial<Record<KpiId, { label: string; hint: string; detail: (k: Kpi) => string; missing: string; better: 1 | -1 | 0; excluded?: string }>> = {
      completed: { label: 'Completed surgeries', hint: 'Surgeries with an end time, or marked done in HIS', detail: k => `of ${k.cases} reservations`, missing: '', better: 0 },
      cancelled: { label: 'Cancelled', hint: 'Cancelled reservations as a share of all reservations dated in the period', detail: k => `${k.count} of ${k.cases} reservations`, missing: '', better: -1 },
      overrun: { label: 'Actual against booked', hint: 'Average actual surgery time less the booked time', detail: k => `average over ${k.cases} surgeries`, missing: 'without all times', better: 0 },
      wait: { label: 'Wait for surgery', hint: 'Median days from the admission request to the day of surgery', detail: k => `median of ${k.cases} surgeries`, missing: 'without a request date', better: -1 },
      emergency: { label: 'Emergency share', hint: 'Completed surgeries booked with emergency priority', detail: k => `${k.count} of ${k.cases} surgeries`, missing: '', better: 0 },
      antibiotic: { label: 'Antibiotic on time', hint: `Pre-op antibiotic given at most ${d.settings.antibioticWindowMinutes} minutes before incision and not after it, of those recorded as given with both times`, detail: k => `${k.count} of ${k.cases} given`, excluded: 'recorded as not given', missing: 'without a record or time', better: 1 },
      'same-day-cancelled': { label: 'Same-day cancellations', hint: 'Reservations whose cancellation was entered on the day of surgery or later, as a share of all reservations', detail: k => `${k.count} of ${k.cases} reservations`, missing: 'cancelled, date not known', better: -1 },
      stay: { label: 'Stay after surgery', hint: 'Median days from the surgery to the discharge', detail: k => `median of ${k.cases} surgeries`, missing: 'not discharged or no date', better: 0 },
      readmission: { label: 'Readmission', hint: `Discharges after surgery followed by another admission within ${d.settings.followUpDays} days, unless that was asked for before the discharge`, detail: k => `${k.count} of ${k.cases} discharges`, excluded: 'planned, not counted', missing: 'not discharged or no date', better: -1 },
      'out-of-hours': { label: 'Out-of-hours surgeries', hint: `Surgeries that started outside ${d.settings.normalHours}${d.settings.weekend ? `, or on ${d.settings.weekend}` : ''}. Public holidays are not known`, detail: k => `${k.count} of ${k.cases} surgeries`, missing: 'without a start time', better: 0 },
      'report-on-time': { label: 'Operative report on time', hint: `Operative reports first saved within ${d.settings.reportHours} hours of the end of surgery; a missing report counts as late after that`, detail: k => `${k.count} of ${k.cases} surgeries`, excluded: 'not due yet', missing: 'without an end time', better: 1 },
      infection: { label: 'Surgical site infection', hint: 'Surgeries with an infection ticked, of those whose infection form says yes or no', detail: k => `${k.count} of ${k.cases} forms`, missing: 'without an answer', better: -1 },
      'blood-loss': { label: 'Blood loss', hint: 'Median blood loss, read from the operative report or else the nursing report', detail: k => `median of ${k.cases} surgeries`, missing: 'without an amount', better: 0 },
      'pre-assessed': { label: 'Anaesthesia check in advance', hint: 'Surgeries with an anaesthesia evaluation dated at least a day before, of those with one. Emergencies are left out', detail: k => `${k.count} of ${k.cases} checked`, excluded: 'left out as emergency', missing: 'without an evaluation', better: 1 },
      contacted: { label: 'Patients contacted before surgery', hint: 'Surgeries whose admission request has an OR coordinator contact on or before the day of surgery', detail: k => `${k.count} of ${k.cases} surgeries`, missing: 'without a request', better: 1 },
      'day-case': { label: 'Day cases', hint: 'Stays with surgery that ended on the day of admission', detail: k => `${k.count} of ${k.cases} stays`, missing: 'not discharged or no date', better: 0 },
      'summary-on-time': { label: 'Discharge summary on time', hint: `Discharge summaries first saved within ${d.settings.reportHours} hours of the discharge; a missing summary counts as late after that`, detail: k => `${k.count} of ${k.cases} stays`, excluded: 'not due yet', missing: 'not discharged or no date', better: 1 },
      'anaesthesia-lead': { label: 'Anaesthesia to first cut', hint: 'Median minutes from the start of anaesthesia to the start of surgery', detail: k => `median of ${k.cases} surgeries`, missing: 'without both times', better: 0 },
    };
    return d.kpis.filter(k => text[k.id]).map(k => {
      const t = text[k.id]!, few = k.unit !== 'count' && k.cases < min, b = before?.find(x => x.id === k.id);
      // A figure that can still rise is not compared: it would always look better than the period before.
      const compare = !few && !k.pending && k.value !== null && b && b.value !== null && !b.pending && (k.unit === 'count' || b.cases >= min);
      const diff = compare ? Math.round((k.value! - b!.value!) * 10) / 10 : 0;
      const target = d.settings.targets[k.id];
      return {
        id: k.id, label: t.label, hint: t.hint,
        few: few && k.cases > 0, cases: k.cases, percent: k.unit === 'percent',
        value: k.cases === 0 && k.unit !== 'count' ? '—' : few ? (k.unit === 'percent' ? `${k.count} of ${k.cases}` : 'Few cases') : this.show(k),
        detail: k.cases === 0 && k.unit !== 'count' ? 'Not recorded in HIS' : few ? `Fewer than ${min} cases` : t.detail(k),
        missing: k.missing > 0 ? `${k.missing} ${t.missing}` : '',
        excluded: k.excluded > 0 ? `${k.excluded} ${t.excluded}` : '',
        pending: k.pending > 0 ? `${k.pending} still within ${d.settings.followUpDays} days` : '',
        change: !compare ? '' : diff === 0 ? 'Same as previous period' : `${diff > 0 ? '▲' : '▼'} ${this.amount(Math.abs(diff), k.unit, true)} on previous period`,
        good: !compare || diff === 0 || t.better === 0 ? null : diff > 0 === t.better > 0,
        target: target === undefined ? '' : `Target ${this.amount(target, k.unit)}`,
      };
    });
  });

  series(id: KpiId): TimePoint[] {
    const d = this.data();
    return (d?.trend ?? []).map(s => {
      const k = s.kpis.find(x => x.id === id)!;
      return {
        id: s.from, label: this.span(s.from, s.to), axis: d!.stepSize === 'month' ? fmtDate(s.from).split(' ')[1] : fmtDate(s.from), value: k.value,
        text: k.value === null ? 'Nothing to measure' : this.show(k), few: k.cases < d!.settings.minimumCases,
        note: k.unit === 'percent' && k.cases ? `${k.count} of ${k.cases}` : k.unit !== 'count' && k.cases ? `${k.cases} surgeries` : undefined,
      };
    });
  }

  bars(groups: KpiGroup[], id: KpiId): BarItem[] {
    const min = this.data()?.settings.minimumCases ?? 1;
    return groups.map(g => {
      const k = g.kpis.find(x => x.id === id)!;
      return { id: String(g.id), name: g.name, value: k.value, text: k.value === null ? '—' : this.show(k), note: k.unit === 'count' ? undefined : (k.unit === 'percent' ? `${k.count} of ${k.cases}` : `${k.cases} surgeries`) + (k.cases < min ? ', few cases' : '') };
    });
  }
  /** No bars: none happened, or HIS holds nothing to tell. */
  none(id: KpiId, text: string): string { return this.data()?.kpis.find(k => k.id === id)?.cases ? text : 'Not recorded in HIS'; }
  /** Without the entries that have nothing to show: 0, or no value in HIS. The tables below the graphs keep them. */
  nonZero(items: BarItem[]): BarItem[] { return items.filter(i => !!i.value); }
  mixes = computed(() => (this.data()?.mixes ?? []).map(m => ({ id: m.id, ...MIXES[m.id], items: m.items.map(i => ({ id: i.id, name: i.name, value: i.count, text: String(i.count) }) satisfies BarItem) })));
  reasons = computed<BarItem[]>(() => (this.data()?.reasons ?? []).map(r => ({ id: r.id, name: r.name, value: r.count, text: String(r.count) })));

  /** A table cell: the value with the cases behind it, or the bare numbers when they are few. */
  cell(kpis: Kpi[], id: KpiId): string {
    const k = kpis.find(x => x.id === id)!;
    if (k.unit === 'count') return String(k.value);
    if (k.value === null) return '—';
    if (k.unit !== 'percent') return `${this.show(k)} (${k.cases})`;
    return k.cases < (this.data()?.settings.minimumCases ?? 1) ? `${k.count} of ${k.cases}` : `${this.show(k)} (${k.count} of ${k.cases})`;
  }

  private show(k: Kpi): string {
    const signed = k.id === 'overrun';
    return k.value === null ? '—' : (!signed ? '' : k.value > 0 ? '+' : k.value < 0 ? '−' : '') + this.amount(signed ? Math.abs(k.value) : k.value, k.unit);
  }
  /** points: a difference between two percentages is in points, not percent. */
  private amount(v: number, unit: Kpi['unit'], points = false): string {
    return unit === 'percent' ? (points ? `${v} points` : `${v}%`) : unit === 'minutes' ? `${v} min` : unit === 'hours' ? `${v} h` : unit === 'ml' ? `${v} ml` : unit === 'days' ? `${v} ${v === 1 ? 'day' : 'days'}` : String(v);
  }

  span(from: string, to: string): string {
    const day = (d: string) => { const [y, m, n] = d.split('-').map(Number); return fmtDate(iso(new Date(y, m - 1, n)) + 'T00:00:00') + (y !== new Date().getFullYear() ? ` ${y}` : ''); };
    return from === to ? day(from) : `${day(from)} to ${day(to)}`;
  }
  time = fmtTime;
  str = (n: number | null) => (n === null ? null : String(n));
}
