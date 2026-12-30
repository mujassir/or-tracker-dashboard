import { Component, computed, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { Auth, erBoardName, isDoctor, toApiError } from '../core/auth';
import { ErBoard, ErPatient, ErPeriodPatients, ErPeriodStep, ErStep, ErWaitId } from '../core/er-models';
import { PageCache } from '../core/page-cache';
import { Period } from '../core/period';
import { fmtDate, fmtDateTime, fmtMinutes, fmtTime } from '../shared/format';
import { injectOpenOrJourney } from '../shared/or-journey';
import { StageStrip, StripStage } from '../shared/stage-strip';

type Group = 'unseen' | 'tests' | 'consult' | 'decision' | 'boarding';
/** step: an ER doctor's tile of the period, instead of the patients in the ER now. */
interface Kept { group: Group | null; doctor: number | null; level: number | null; step?: ErPeriodStep | null; page?: number; }
interface Tile { id: Group; label: string; count: number; detail: string; late: string; }

const GROUPS: { id: Group; label: string; waits: ErWaitId[] }[] = [
  { id: 'unseen', label: 'Waiting for a doctor', waits: ['triage', 'doctor'] },
  { id: 'tests', label: 'Waiting for results', waits: ['tests'] },
  { id: 'consult', label: 'Waiting for a consult', waits: ['consult'] },
  { id: 'decision', label: 'Waiting for a decision', waits: ['decision'] },
  { id: 'boarding', label: 'Admitted, still in the ER', waits: ['boarding'] },
];
const STATUS: Record<ErStep['status'], string> = { done: 'Done', now: 'Waiting', pending: 'To come', missing: 'Not recorded in HIS', none: 'Not needed' };
/** Names that fit under a dot; the others use the step's label. */
const SHORT: Partial<Record<ErStep['id'], string>> = { tests: 'Tests', decision: 'Decision', approval: 'Insurance', bed: 'Bed' };

/**
 * ER Doctor Board (/er-board), the start page and Dashboard of an ER doctor: who is in the ER now and what each patient waits for, past-target waits first. An ER doctor sees their own
 * patients, the count of those not seen yet, and their patients of the header's period, finished visits too; an admin sees the department. It reads HIS again by itself while it is on screen.
 */
@Component({
  selector: 'v-er-board',
  imports: [RouterLink, StageStrip],
  host: { '(document:visibilitychange)': 'shown()' },
  template: `
    <div class="head">
      <div>
        <h1>{{ name() }}</h1>
        <p class="muted">{{ mine() ? 'Your patients in the emergency department now and what each is waiting for, and those who arrived in the period.' : 'Everyone in the emergency department now, and what each patient is waiting for.' }}</p>
      </div>
      @if (data(); as d) { <span class="faint small" role="status">Read from HIS at {{ time(d.readAt) }}{{ busy() ? ' · updating…' : '' }}</span> }
    </div>

    @if (error()) {
      <p class="notice bad" role="alert">{{ error() }}{{ data() ? ' The list below is from ' + time(data()!.readAt) + '.' : '' }} <button type="button" class="btn" (click)="load()">Try again</button></p>
    }
    @if (!data() && busy()) { <p class="card muted" role="status"><span class="v-spin" aria-hidden="true"></span> Loading from HIS…</p> }

    @if (data(); as d) {
      @if (mine()) {
        <p class="notice" [class.warn]="d.unseen.overTarget > 0">
          @if (d.unseen.count) {
            <strong>{{ d.unseen.count }}</strong> {{ d.unseen.count === 1 ? 'patient has' : 'patients have' }} not been seen by a doctor in the department, the longest waiting {{ mins(d.unseen.longestMinutes) }}{{ d.unseen.overTarget ? '; ' + d.unseen.overTarget + ' past target' : '' }}.
          } @else { Every patient in the department has been seen by a doctor. }
        </p>
      }

      @if (mine()) { <h2 class="row-title">In the ER now</h2> }
      <div class="tiles" [class.six]="mine()" role="group" aria-label="Show patients by what they wait for">
        @if (mine()) {
          <button type="button" class="tile" [class.on]="!group() && !step()" [attr.aria-pressed]="!group() && !step()" (click)="pick({ group: null })">
            <span class="l">My patients now</span><span class="v">{{ all().count }}</span><span class="d">{{ all().count ? 'longest stay ' + mins(all().longest) : 'nobody' }}</span>
            @if (all().late) { <span class="d bad">{{ all().late }} past target</span> }
          </button>
        }
        @for (t of tiles(); track t.id) {
          <button type="button" class="tile" [class.on]="group() === t.id" [attr.aria-pressed]="group() === t.id" (click)="pick({ group: group() === t.id ? null : t.id })">
            <span class="l">{{ t.label }}</span><span class="v">{{ t.count }}</span><span class="d">{{ t.detail }}</span>
            @if (t.late) { <span class="d bad">{{ t.late }}</span> }
          </button>
        }
      </div>

      @if (mine()) {
        <!-- The period of the header: how far the patients who arrived in it came. A tile lists its patients. -->
        <h2 class="row-title">Arrived {{ day(period.range().from) }} to {{ day(period.range().to) }} @if (past(); as h) { <span class="faint small">read from HIS at {{ time(h.readAt) }}</span> }</h2>
        @if (pastError()) { <p class="notice bad" role="alert">{{ pastError() }} <button type="button" class="btn" (click)="loadPast()">Try again</button></p> }
        @if (pastTiles(); as ts) {
          <div class="tiles six" [class.stale]="pastBusy()" role="group" aria-label="Show patients who arrived in the period">
            @for (t of ts; track t.id) {
              <button type="button" class="tile" [class.on]="step() === t.id" [attr.aria-pressed]="step() === t.id" (click)="pick({ step: step() === t.id ? null : t.id })">
                <span class="l">{{ t.label }}</span><span class="v">{{ t.count }}@if (t.of !== null) { <span class="of">of {{ t.of }}</span> }</span><span class="d">{{ t.detail }}</span>
              </button>
            }
          </div>
        } @else if (pastBusy()) { <p class="faint small" role="status"><span class="v-spin" aria-hidden="true"></span> Loading the period from HIS…</p> }
      }

      <div class="filters">
        @if (!mine()) {
          <label class="field">ER doctor
            <select (change)="pick({ doctor: num($any($event.target).value) })">
              <option value="" [selected]="doctor() === null">All doctors</option>
              @for (o of doctors(); track o.id) { <option [value]="o.id" [selected]="doctor() === o.id">{{ o.name }}</option> }
            </select></label>
        }
        <label class="field">Triage level
          <select (change)="pick({ level: num($any($event.target).value) })">
            <option value="" [selected]="level() === null">All levels</option>
            @for (l of [1, 2, 3, 4, 5]; track l) { <option [value]="l" [selected]="level() === l">Level {{ l }}</option> }
          </select></label>
        <span class="muted count" role="status">@if (step()) { {{ listed() }} } @else { {{ rows().length }} of {{ d.patients.length }} patients{{ mine() ? ' in the ER now' : '' }} }</span>
        @if (group() || step() || doctor() !== null || level() !== null) { <button type="button" class="btn ghost" (click)="pick({ group: null, step: null, doctor: null, level: null })">Show all</button> }
      </div>

      <!-- Each patient as a row with the journey graph, as on the OR dashboard; a row opens the full journey. -->
      <ul class="jr-list" [class.stale]="step() && pastBusy()" aria-label="Patients and their ER journeys">
        @for (c of cards(); track c.p.assessmentNo) {
          @let p = c.p;
          <li class="jr" (click)="open(p)">
            <div class="who">
              <span><a class="name" routerLink="/er-journey" [queryParams]="{ visit: p.assessmentNo }" (click)="$event.stopPropagation()">{{ p.name ?? 'Name not in HIS' }}</a> <span class="lvl" [attr.data-l]="p.level">{{ p.level ? 'Level ' + p.level : 'Not triaged' }}</span></span>
              <span class="sub">MRN {{ p.mrn }}{{ p.ageYears !== null ? ' · ' + p.ageYears + ' y' : '' }}{{ p.sex ? ' ' + p.sex : '' }}{{ p.erBed ? ' · Bed ' + p.erBed : '' }}</span>
              @if (p.complaint) { <span class="complaint">{{ p.complaint }}</span> }
              <span class="sub">@if (p.outcome === 'in-er') { In the ER {{ mins(p.stayMinutes) }}, since {{ step() ? dateTime(p.arrivedOn) : time(p.arrivedOn) }} } @else { Arrived {{ dateTime(p.arrivedOn) }}, {{ mins(p.stayMinutes) }} in the ER }</span>
              @if (!mine()) { <span class="sub">{{ p.doctor ?? 'No doctor in HIS' }}</span> }
            </div>
            <div class="graph">
              <v-stage-strip [stages]="c.stages" [times]="true" />
              <div class="now">
                @if (p.outcome !== 'in-er') { <span><strong>{{ ended(p) }}</strong>{{ endedMore(p) }}</span> }
                @else if (p.stayMinutes > d.maxHours * 60) { <span class="muted">Never closed in HIS, so not on the list of patients in the ER now</span> }
                @else if (p.wait; as w) { <span [class.bad]="w.tone === 'red'" [class.warn]="w.tone === 'amber'">Waiting for: <strong>{{ w.label }}</strong> · {{ mins(w.minutes) }}{{ late(p) }}</span> }
                @if (p.admitted) { <span class="muted">{{ p.outcome === 'in-er' ? 'Admitting' : 'Admitted' }} to {{ p.clinic ?? 'a clinic not in HIS' }}{{ p.admittingDoctor ? ', ' + p.admittingDoctor : '' }}</span> }
                @if (orAdt(p); as o) { <span class="or-adt"><strong>OR ADT</strong>{{ o }}</span> }
                @if (p.orJourney) { <button type="button" class="btn or-btn" (click)="$event.stopPropagation(); openOr(p)">OR journey</button> }
              </div>
            </div>
          </li>
        } @empty { <li class="muted">{{ step() ? (past() ? 'No patients to show for this period.' : 'Loading…') : d.patients.length ? 'No patients match these filters.' : mine() ? 'None of your patients is in the ER now.' : 'Nobody is in the ER now.' }}</li> }
      </ul>
      @if (step() && past(); as h) {
        @if (h.total > h.pageSize) {
          <nav class="pager" aria-label="Pages of patients">
            <button type="button" class="btn" (click)="page.set(h.page - 1)" [disabled]="h.page <= 1 || pastBusy()">‹ Prev</button>
            <button type="button" class="btn" (click)="page.set(h.page + 1)" [disabled]="h.page * h.pageSize >= h.total || pastBusy()">Next ›</button>
          </nav>
        }
      }
      <p class="faint small foot">Doctor targets from arrival: {{ targets() }}. {{ step() ? 'Latest arrival first.' : 'Waits past target come first, then the most urgent level.' }} Visits still open in HIS after {{ d.maxHours }} hours are left out.</p>
    }
  `,
  styles: `
    :host { display: block; }
    .head { display: flex; flex-wrap: wrap; gap: 8px 16px; justify-content: space-between; align-items: flex-end; margin-bottom: 12px; }
    .small { font-size: 12.5px; }
    .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(148px, 1fr)); gap: 12px; margin-bottom: 14px; }
    @media (min-width: 1100px) { .tiles { grid-template-columns: repeat(5, minmax(0, 1fr)); } .tiles.six { grid-template-columns: repeat(6, minmax(0, 1fr)); } }
    .tile { font: inherit; text-align: left; cursor: pointer; display: flex; flex-direction: column; padding: 12px 16px; color: var(--text); border: 1px solid var(--border); border-radius: var(--radius);
            background: var(--surface); box-shadow: var(--shadow-sm); transition: border-color var(--fast); }
    .tile:hover, .tile.on { border-color: var(--accent); } .tile.on { background: var(--accent-soft); }
    .tile .l { font-size: 13px; font-weight: 600; color: var(--text-2); } .tile .v { font-size: 26px; line-height: 1.35; font-weight: 700; }
    .tile .d { font-size: 12.5px; color: var(--text-2); } .tile .d.bad { color: var(--bad); font-weight: 600; }
    .row-title { font-size: 14px; margin: 0 0 8px; } .row-title .small { font-weight: 400; margin-left: 6px; } .tile .of { margin-left: 4px; font-size: 13px; font-weight: 500; color: var(--text-3); }
    .stale { opacity: .55; } .pager { display: flex; justify-content: flex-end; gap: 6px; margin-top: 12px; } .pager .btn:disabled { opacity: .45; cursor: default; }
    .filters { display: flex; flex-wrap: wrap; gap: 10px 14px; align-items: flex-end; margin-bottom: 12px; } .count { padding-bottom: 8px; }
    ul.jr-list { list-style: none; margin: 0; padding: 0; display: grid; gap: 8px; }
    li.jr { display: grid; grid-template-columns: minmax(200px, 270px) minmax(0, 1fr); gap: 18px; align-items: center; padding: 10px 14px; cursor: pointer;
            border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface-solid); transition: background var(--fast), border-color var(--fast); }
    li.jr:hover { background: var(--surface-hover); border-color: var(--border-strong); }
    @media (max-width: 760px) { li.jr { grid-template-columns: minmax(0, 1fr); gap: 8px; } }
    .who { display: flex; flex-direction: column; gap: 1px; min-width: 0; } .name { font-weight: 620; } .sub { font-size: 12.5px; color: var(--text-2); }
    .complaint { font-size: 12.5px; font-weight: 600; color: var(--accent-strong); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .graph { min-width: 0; } .now { display: flex; flex-wrap: wrap; gap: 2px 16px; align-items: center; padding: 2px 4px 0; font-size: 12.5px; } .or-adt { color: var(--accent-strong); } .or-btn { padding: 2px 10px; font-size: 12.5px; } .now .bad { color: var(--bad); font-weight: 600; } .now .warn { color: var(--warn); font-weight: 600; }
    .lvl { display: inline-block; white-space: nowrap; font-size: 12px; font-weight: 650; padding: 1px 8px; margin-left: 4px; border-radius: 6px; background: var(--surface-3); color: var(--text-2); }
    .lvl[data-l='1'] { background: var(--bad); color: var(--on-bad); } .lvl[data-l='2'] { background: var(--bad-soft); color: var(--bad); } .lvl[data-l='3'] { background: var(--warn-soft); color: var(--warn); }
    .foot { margin-top: 10px; }
  `,
})
export class ErBoardPage {
  private api = inject(Api);
  private auth = inject(Auth);
  private cache = inject(PageCache);
  private router = inject(Router);
  openOr = injectOpenOrJourney();
  private timer: ReturnType<typeof setTimeout> | null = null;
  private gone = false;

  mine = computed(() => isDoctor(this.auth.user()));
  name = computed(() => erBoardName(this.auth.user()));
  /** An ER doctor's first tile: all of their patients, whatever the tile picked. */
  all = computed(() => { const list = this.byDoctorAndLevel(); return { count: list.length, late: list.filter(p => p.wait?.tone === 'red').length, longest: Math.max(0, ...list.map(p => p.stayMinutes)) }; });
  data = signal<ErBoard | null>(null);
  busy = signal(false);
  error = signal<string | null>(null);
  group = signal<Group | null>(null);
  doctor = signal<number | null>(null);
  level = signal<number | null>(null);

  period = inject(Period);
  step = signal<ErPeriodStep | null>(null);
  page = signal(1);
  past = signal<ErPeriodPatients | null>(null);
  pastBusy = signal(false);
  pastError = signal<string | null>(null);
  private pastSeq = 0;

  readonly time = fmtTime;
  readonly dateTime = fmtDateTime;
  readonly day = (d: string) => fmtDate(d);
  readonly mins = fmtMinutes;
  readonly num = (v: string) => (v === '' ? null : Number(v));

  constructor() {
    const kept = this.cache.view<Kept>('er-board');
    if (kept) { this.group.set(kept.group); this.doctor.set(kept.doctor); this.level.set(kept.level); this.step.set(this.mine() ? kept.step ?? null : null); this.page.set(kept.page ?? 1); }
    this.data.set(this.cache.get<ErBoard>('er-board', 0)?.data ?? null);
    inject(DestroyRef).onDestroy(() => { this.gone = true; if (this.timer) clearTimeout(this.timer); });
    void this.load(false);
    if (!this.mine()) return;
    let last = this.period.range();
    effect(() => {
      const range = this.period.range();
      this.step(); this.level(); this.page();
      untracked(() => {
        if (range !== last) { last = range; this.past.set(null); if (this.page() !== 1) { this.page.set(1); return; } } // the page's change runs this again
        this.keep();
        void this.loadPast();
      });
    });
  }

  /** The doctor's patients of the period; quiet: asked again by itself, behind what is shown. */
  async loadPast(quiet = false): Promise<void> {
    const seq = ++this.pastSeq, q = { ...this.period.range(), step: this.step() ?? 'arrived', level: this.level(), page: this.page() }, key = `er-patients|${JSON.stringify(q)}`;
    const kept = this.cache.get<ErPeriodPatients>(key, 60_000);
    if (kept) this.past.set(kept.data);
    this.pastBusy.set(!quiet && !kept);
    if (!quiet) this.pastError.set(null);
    if (kept?.fresh) return;
    try {
      const d = await this.cache.fetchOnce(key, () => firstValueFrom(this.api.get<ErPeriodPatients>('er/patients', { ...q, refresh: quiet || null })));
      if (seq === this.pastSeq) { this.past.set(d); this.pastError.set(null); }
    } catch (e) { if (seq === this.pastSeq) { this.pastError.set(toApiError(e).message); if (!kept) this.past.set(null); } } finally { if (seq === this.pastSeq) this.pastBusy.set(false); }
  }

  pick(p: Partial<Kept>): void {
    if (p.group !== undefined) { this.group.set(p.group); this.step.set(null); }
    if (p.step !== undefined) { this.step.set(p.step); this.group.set(null); }
    this.page.set(1);
    if (p.doctor !== undefined) this.doctor.set(p.doctor);
    if (p.level !== undefined) this.level.set(p.level);
    this.keep();
  }
  private keep(): void { this.cache.keepView('er-board', { group: this.group(), doctor: this.doctor(), level: this.level(), step: this.step(), page: this.page() } satisfies Kept); }

  async load(refresh = true): Promise<void> {
    if (this.busy()) return;
    if (this.timer) clearTimeout(this.timer);
    this.busy.set(true);
    try {
      this.data.set(await this.cache.fetchOnce('er-board', () => firstValueFrom(this.api.get<ErBoard>('er/board', { refresh: refresh || null }))));
      this.error.set(null);
      if (refresh && this.mine() && !this.pastBusy()) void this.loadPast(true);
    } catch (e) { this.error.set(toApiError(e).message); } finally {
      this.busy.set(false);
      // A page out of sight does not ask; it does so at once when it is shown again.
      if (!this.gone) this.timer = setTimeout(() => { this.timer = null; if (document.visibilityState === 'visible') void this.load(); }, (this.data()?.refreshSeconds ?? 60) * 1000);
    }
  }
  shown(): void { if (document.visibilityState === 'visible' && !this.timer) void this.load(); }

  private byDoctorAndLevel = computed(() => (this.data()?.patients ?? []).filter(p => (this.doctor() === null || p.doctorId === this.doctor()) && (this.level() === null || p.level === this.level())));
  private inGroup = (p: ErPatient, g: Group) => !!p.wait && GROUPS.find(x => x.id === g)!.waits.includes(p.wait.id);
  rows = computed(() => { const g = this.group(); return g ? this.byDoctorAndLevel().filter(p => this.inGroup(p, g)) : this.byDoctorAndLevel(); });

  cards = computed(() => (this.step() ? this.past()?.patients ?? [] : this.rows()).map(p => ({ p, stages: p.steps.map(s => this.stage(p, s)) })));

  tiles = computed<Tile[]>(() => GROUPS.map(g => {
    const list = this.byDoctorAndLevel().filter(p => this.inGroup(p, g.id)), late = list.filter(p => p.wait!.tone === 'red').length;
    return { id: g.id, label: g.label, count: list.length, detail: list.length ? `longest ${fmtMinutes(Math.max(...list.map(p => p.wait!.minutes)))}` : 'nobody', late: late ? `${late} past target` : '' };
  }));
  doctors = computed(() => [...new Map((this.data()?.patients ?? []).map(p => [p.doctorId, p.doctor ?? `Doctor ${p.doctorId}`])).entries()]
    .map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name)));
  targets = computed(() => Object.entries(this.data()?.targets.doctorMinutes ?? {}).map(([l, m]) => `level ${l} ${m} min`).join(', '));

  /** The period's funnel. "of" is the patients the step can count; the last three share out those who left. */
  pastTiles = computed(() => {
    const c = this.past()?.counts;
    if (!c) return null;
    const gone = c.ward + c.or, n = (x: number, one: string) => (x ? `${x} ${one}` : '');
    const tile = (id: ErPeriodStep, label: string, count: number, of: number | null, detail: string) => ({ id, label, count, of, detail });
    return [
      tile('arrived', 'Arrived', c.arrived, null, n(c.inEr, 'still in the ER') || 'none still in the ER'),
      tile('seen', 'Seen by a doctor', c.seen, c.arrived, 'first contact in HIS'),
      tile('admitted', 'Admitted', c.admitted, c.arrived, 'decision to admit made'),
      tile('moved', 'On ward or in OR', gone, c.admitted, [n(c.ward, 'ward'), n(c.or, 'OR')].filter(Boolean).join(', ') || 'of those admitted'),
      tile('home', 'Discharged', c.home, c.arrived, 'seen, not admitted'),
      tile('unseen', 'Left unseen', c.unseen, c.arrived, 'no doctor contact in HIS'),
    ];
  });
  listed = computed(() => { const h = this.past(); return !h ? 'Loading…' : h.total ? `${(h.page - 1) * h.pageSize + 1}–${Math.min(h.page * h.pageSize, h.total)} of ${h.total} patients of the period` : 'No patients'; });

  /** Where a finished patient went, and when. */
  ended(p: ErPatient): string { return { 'in-er': '', ward: 'Arrived on ward', or: 'OR ADT', admitted: 'Admitted, left the ER', discharged: 'Discharged', unseen: 'Left without being seen' }[p.outcome]; }
  endedMore(p: ErPatient): string {
    const at = p.steps.find(s => s.id === 'left')?.at, how = p.admitted ? null : p.steps.find(s => s.id === 'decision')?.detail;
    return [at ? fmtDateTime(at) : 'no time in HIS', how].filter(Boolean).map(x => ` · ${x}`).join('');
  }

  /** A step for the shared journey strip: amber while it is waited for, red once past target (for an admitted patient, the whole wait's target). */
  private stage(p: ErPatient, s: ErStep): StripStage {
    const red = s.status === 'now' && (s.tone === 'red' || (p.admitted && p.wait?.tone === 'red'));
    return {
      id: s.id, label: s.label, short: SHORT[s.id], status: s.status === 'done' ? 'done' : s.status === 'now' ? 'pending' : 'missing', statusText: STATUS[s.status], off: s.status === 'none',
      when: s.at, who: s.who, detail: [s.detail, s.minutes === null ? null : fmtMinutes(s.minutes)].filter(Boolean).join(' · ') || null, warning: red ? 'past target' : null,
    };
  }

  /** The surgery of a patient who went, or is on the way, to the OR: procedure, theatre, planned time and surgeon. */
  orAdt(p: ErPatient): string {
    const s = p.steps.find(x => x.id === 'left' && x.label === 'OR ADT');
    return s ? [s.detail, s.who].filter(Boolean).map(x => ` · ${x}`).join('') : '';
  }

  open(p: ErPatient): void { void this.router.navigate(['/er-journey'], { queryParams: { visit: p.assessmentNo } }); }

  late(p: ErPatient): string {
    const w = p.wait!;
    return w.targetMinutes === null ? '' : w.minutes > w.targetMinutes ? ` · ${fmtMinutes(w.minutes - w.targetMinutes)} past target` : ` of ${fmtMinutes(w.targetMinutes)}`;
  }
}
