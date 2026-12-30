import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { DashboardCache, TilePart } from '../core/dashboard-cache';
import { MissedStore } from '../core/missed-store';
import { DashboardHeader, JourneyMilestone, JourneyPhase, MissedOpportunities, PatientList, PatientRow } from '../core/models';
import { Period } from '../core/period';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtTime } from '../shared/format';
import { PeriodPicker } from '../shared/period-picker';
import { StageStrip } from '../shared/stage-strip';

/** One part of the dashboard, read from HIS on its own request so a slow query holds up only its own section. */
class Section<T> {
  readonly data = signal<T | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  private seq = 0;

  /**
   * Loads the section; a response that arrives after a newer load, a show or a reset is ignored. Keeps the old data on screen while it
   * reloads. Quiet (a background refresh of data already shown): no loading state, and a failure keeps the data shown.
   */
  async load(fetch: () => Promise<T>, quiet = false): Promise<T | null> {
    const mine = ++this.seq;
    if (!quiet) { this.loading.set(true); this.error.set(null); }
    try {
      const d = await fetch();
      if (mine !== this.seq) return null;
      this.data.set(d);
      return d;
    } catch (e) {
      if (mine === this.seq && !quiet) { this.error.set(toApiError(e).message); this.data.set(null); }
      return null;
    } finally {
      if (mine === this.seq) this.loading.set(false);
    }
  }

  /** Shows data at once (kept from an earlier visit); a load still on its way is ignored. */
  show(d: T): void { this.seq++; this.data.set(d); this.loading.set(false); this.error.set(null); }

  reset(): void { this.seq++; this.data.set(null); this.loading.set(false); this.error.set(null); }
}

type SectionKey = 'patients';

/**
 * The doctor's landing dashboard (issue #1): the journey funnel of the period's surgical patients as tiles (a tile lists the patients it counts),
 * then each patient's journey graph, in-progress journeys first. Read from HIS.
 */
@Component({
  selector: 'v-dashboard',
  imports: [RouterLink, NgTemplateOutlet, StageStrip, PeriodPicker],
  template: `
    <div class="head">
      <div>
        <h1>Dashboard</h1>
      </div>
      @if (viewing.doctor()) { <v-period-picker /> }
    </div>

    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else {
      @if (head.error()) {
        <p class="notice bad" role="alert">{{ head.error() }} <button type="button" class="btn small-btn" (click)="load()">Try again</button></p>
      } @else {
        <!-- Missed opportunities: surgery requested that never happened (not the period's: the last months, as of now). -->
        @if (missed.data(); as mo) {
          @if (mo.cases.length && !missedClosed()) {
            <div class="missed-wrap">
            <a class="missed-card" routerLink="/missed" aria-label="Open the missed opportunities">
              <span class="mc-n">{{ mo.cases.length }}</span>
              <span class="mc-text">
                <strong>Missed opportunities</strong>
                <span class="muted">Surgery requested in the last {{ mo.settings.lookbackDays }} days that never happened and nothing is booked
                  @if (mo.contacted.none) { · <span class="mc-bad">{{ mo.contacted.none }} never contacted</span> }
                  @if (mo.contacted['no-response']) { · {{ mo.contacted['no-response'] }} not responding }</span>
              </span>
              <span class="mc-go">View <span aria-hidden="true">›</span></span>
            </a>
            <!-- Closed: not shown again today for this doctor. -->
            <button type="button" class="mc-close" title="Close: not shown again today" aria-label="Close the missed opportunities alert for today"
                    (click)="closeMissed()"><span aria-hidden="true">×</span></button>
            </div>
          }
        }

        <!-- The journey funnel: of the period's patients, how many reached each milestone. A tile lists the patients it counts. -->
        @if (milestones(); as ms) {
          <section class="counts" aria-label="Patient journey milestones" [class.stale]="patients.loading()">
            <div class="grid tiles four">
              @for (m of ms; track m.id) {
                @if (m.phases; as phases) {
                  <!-- Planned: everyone, split by where the surgery stands; each part filters the list. -->
                  <div class="tile planned" [class.on]="isMainOn(m)" [class.alert]="m.held > 0">
                    <button type="button" class="tile-main" [attr.aria-pressed]="isMainOn(m)" [attr.title]="m.hint + '. Click: these ' + m.reached + ' patients.'"
                            (click)="m.id === 'planned' ? showAll() : pick(m)">
                      <span class="faint">{{ m.label }}</span>
                      <strong class="val">{{ m.reached }}@if (m.stage) { <span class="of">of {{ m.total }}</span> }</strong>
                    </button>
                    <span class="small phases">
                      <!-- All done: the done parts give way to "All done"; a part outside the number (cancelled) still shows. -->
                      @if (allDone(m)) { <span class="all-done">All done</span> }
                      <!-- Parts with nobody in them are left out (one still picked stays, to unpick it). -->
                      @for (ph of phases; track ph.id) {
                        @if ((ph.count > 0 || isPart(m, ph)) && (!allDone(m) || ph.id === 'cancelled')) {
                          <button type="button" class="phase" [class]="ph.id" [class.on]="isPart(m, ph)"
                                  [attr.aria-pressed]="isPart(m, ph)" [attr.title]="ph.hint + '. Click: just these patients.'" (click)="pickPart(m, ph)">
                            {{ ph.count }} {{ ph.label }}</button>
                        }
                      }
                    </span>
                  </div>
                } @else {
                <button type="button" class="stat tile" [class.on]="isOn(m)" [class.alert]="m.held > 0" [attr.aria-pressed]="isOn(m)"
                        [attr.title]="m.hint + '. Click: these ' + m.reached + ' patients.'" (click)="pick(m)">
                  <span class="faint">{{ m.label }}</span>
                  <strong class="val">{{ m.reached }}@if (m.stage) { <span class="of">of {{ m.total }}</span> }</strong>
                  <span class="small sub">
                    @if (m.held > 0) { <span class="held">{{ m.held }} held up</span> }
                    @if (m.waiting > 0) { <span class="waiting">{{ m.waiting }} waiting here</span> }
                    @if (!m.stage) { <span class="faint">{{ periodText() }}</span> }
                    @else if (m.held === 0 && m.waiting === 0) { <span class="faint">{{ m.reached === m.total ? 'All done' : 'None waiting here' }}</span> }
                  </span>
                </button>
                }
              }
            </div>
          </section>
        } @else if (planned() || tilesError()) {
          <!-- Before the journey steps are in: the plain count from the list query, then the steps' tiles. -->
          <section class="counts" aria-label="Patient journey milestones">
            @if (planned(); as pc) {
              <div class="grid tiles four">
                <div class="tile planned">
                  <button type="button" class="tile-main" title="Surgeries planned in the period (not cancelled). Click: every patient." (click)="showAll()">
                    <span class="faint">Planned</span>
                    <strong class="val">{{ pc.total }}</strong>
                  </button>
                  @if (pc.cancelled) { <span class="small phases"><span class="phase cancelled static">{{ pc.cancelled }} cancelled</span></span> }
                </div>
              </div>
            }
            @if (tilesError(); as msg) {
              <p class="notice bad" role="alert">{{ msg }} <button type="button" class="btn small-btn" (click)="loadTiles()">Try again</button></p>
            } @else {
              <p class="faint small skel-note steps-note" role="status"><span class="spinner" aria-hidden="true"></span> Loading the journey steps from HIS…</p>
            }
          </section>
        } @else {
          <ng-container *ngTemplateOutlet="skeleton; context: { rows: [1], label: 'the journey milestones' }" />
        }

        <!-- Each surgery as a row with its journey graph; a row opens the full journey. -->
        <section class="journeys" aria-label="Patient journeys" [attr.aria-busy]="patients.loading()" [class.stale]="patients.loading() && patients.data()">
          @if (patients.error()) {
            <ng-container *ngTemplateOutlet="failed; context: { msg: patients.error(), key: 'patients' }" />
          } @else if (ready(patients); as pl) {
            @if (pl.patients.length === 0) {
              <p class="empty">@if (filter(); as f) { No patient has reached “{{ f.label }}” yet. } @else if (part(); as pt) { No “{{ pt.label }}” patient in this period. } @else { No surgical patient in this period. }</p>
            } @else {
              <ul class="jr-list">
                @for (p of pl.patients; track p.reservationId) {
                  <li class="jr" tabindex="0" role="link" [attr.aria-label]="'Open the journey of ' + (p.patientName || 'patient ' + p.patientId)"
                      (click)="open(p)" (keyup.enter)="open(p)">
                    <div class="who">
                      <strong>{{ p.patientName || 'Patient ' + p.patientId }}</strong>
                      @if (p.cancelled) { <span class="chip bad">Cancelled</span> }
                      @if (p.emergency) { <span class="chip bad">Emergency</span> }
                      <span class="faint small">MRN {{ p.mrn || p.patientId }}@if (p.ageYears !== null || p.sex) { · {{ p.ageYears ?? '—' }}{{ p.sex ? ', ' + p.sex : '' }} }</span>
                      <span class="proc small">{{ firstProcedure(p) }}</span>
                      <span class="faint small">{{ when(p) }}@if (p.theatre) { · {{ p.theatre }} }</span>
                    </div>
                    <div class="graph">
                      <v-stage-strip [stages]="p.stages" />
                      @if (p.waitText && !p.cancelled) { <span class="wait small" [class.late]="p.waitWarning">{{ p.waitText }}</span> }
                    </div>
                  </li>
                }
              </ul>
              <nav class="pager" aria-label="Pages of patients">
                <span class="faint small">{{ (pl.page - 1) * pl.pageSize + 1 }}–{{ Math.min(pl.page * pl.pageSize, pl.total) }} of {{ pl.total }}</span>
                <span class="grow"></span>
                <a class="btn" routerLink="/patients">Patients list</a>
                <button class="btn" type="button" (click)="goPage(pl.page - 1)" [disabled]="pl.page <= 1">‹ Prev</button>
                <button class="btn" type="button" (click)="goPage(pl.page + 1)" [disabled]="pl.page * pl.pageSize >= pl.total">Next ›</button>
              </nav>
            }
          } @else {
            <ng-container *ngTemplateOutlet="skeleton; context: { rows: [1,1,1], label: 'patient journeys' }" />
          }
        </section>
      }
    }

    <ng-template #skeleton let-rows="rows" let-label="label">
      <div class="skel" role="status" aria-live="polite">
        <div class="skel-line w40"></div>
        @for (i of rows; track $index) { <div class="skel-block"></div> }
        <p class="faint small skel-note"><span class="spinner" aria-hidden="true"></span> Loading {{ label }} from HIS…</p>
      </div>
    </ng-template>
    <ng-template #failed let-msg="msg" let-key="key">
      <p class="notice bad" role="alert">{{ msg }} <button type="button" class="btn small-btn" (click)="reload(key)">Try again</button></p>
    </ng-template>
  `,
  styles: `
    .missed-wrap { position: relative; margin-bottom: 14px; }
    .mc-close { all: unset; box-sizing: border-box; position: absolute; top: 6px; right: 6px; width: 26px; height: 26px; display: grid; place-items: center;
                border-radius: 50%; cursor: pointer; color: var(--text-3); font-size: 18px; line-height: 1; }
    .mc-close:hover { background: var(--surface-hover); color: var(--text); }
    .mc-close:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .missed-card { display: flex; align-items: center; gap: 14px; padding: 12px 44px 12px 16px; border-radius: var(--radius);
                   border: 1px solid color-mix(in srgb, var(--bad) 30%, var(--border)); background: var(--surface-solid); color: inherit; text-decoration: none; }
    .missed-card:hover { border-color: var(--bad); }
    .missed-card:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .mc-n { font-size: 26px; font-weight: 700; color: var(--bad); font-variant-numeric: tabular-nums; min-width: 32px; text-align: center; }
    .mc-text { display: flex; flex-direction: column; gap: 2px; flex: 1; font-size: 13px; }
    .mc-text strong { font-size: 14px; }
    .mc-bad { color: var(--bad); font-weight: 600; }
    .mc-go { font-weight: 600; color: var(--accent-strong); white-space: nowrap; }
    h1 { margin: 0 0 4px; }
    .head { display: flex; flex-wrap: wrap; gap: 10px 16px; justify-content: space-between; align-items: center; margin-bottom: 16px; }
    .small { font-size: 12.5px; }
    .counts { margin-bottom: 16px; }
    button.tile { all: unset; box-sizing: border-box; cursor: pointer; display: flex; flex-direction: column; gap: 2px; padding: 12px 14px; min-width: 0;
                  border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface); box-shadow: var(--shadow-sm);
                  transition: border-color var(--fast), background var(--fast); }
    button.tile:hover { border-color: var(--border-strong); }
    /* A tile: a button for the patients its number counts, and one per part under it. */
    .tile.planned { display: flex; flex-direction: column; gap: 4px; padding: 12px 14px; min-width: 0; border: 1px solid var(--border); border-radius: var(--radius-sm);
                    background: var(--surface); box-shadow: var(--shadow-sm); }
    .tile.planned.alert { border-color: var(--bad); }
    .tile.planned.on { border-color: var(--accent); background: var(--accent-soft); box-shadow: 0 0 0 1px var(--accent); }
    .tile-main { all: unset; cursor: pointer; display: flex; flex-direction: column; gap: 2px; border-radius: 6px; }
    .tile-main:focus-visible, .phase:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .phases { display: flex; flex-wrap: wrap; gap: 4px; }
    .all-done { color: var(--good); font-weight: 600; }
    .phase { all: unset; cursor: pointer; padding: 1px 7px; border-radius: 999px; border: 1px solid var(--border); background: var(--surface-solid);
             font-weight: 600; white-space: nowrap; color: var(--text-2); }
    .phase:hover { border-color: var(--border-strong); }
    .phase.upcoming { color: var(--accent-strong); }
    .phase.overdue { color: var(--bad); }
    .phase.ongoing { color: var(--warn); }
    .phase.completed { color: var(--good); }
    .phase.cancelled { color: var(--text-2); }
    .phase.static { cursor: default; }
    .steps-note { margin-top: 10px; }
    .phase.cancelled.on { background: var(--text-2); border-color: var(--text-2); }
    .phase.done { color: var(--good); }
    .phase.held { color: var(--bad); }
    .phase.pending { color: var(--warn); }
    .phase.missing { color: var(--text-2); }
    .phase.done.on { background: var(--good); border-color: var(--good); }
    .phase.held.on { background: var(--bad); border-color: var(--bad); }
    .phase.pending.on { background: var(--warn); border-color: var(--warn); }
    .phase.missing.on { background: var(--text-2); border-color: var(--text-2); }
    .phase.cash { color: var(--text-2); }
    .phase.requested { color: var(--warn); }
    .phase.approved { color: var(--good); }
    .phase.not-requested { color: var(--bad); }
    .phase.on { color: #fff; background: var(--accent); border-color: var(--accent); }
    .phase.overdue.on { background: var(--bad); border-color: var(--bad); }
    .phase.ongoing.on { background: var(--warn); border-color: var(--warn); }
    .phase.completed.on, .phase.approved.on { background: var(--good); border-color: var(--good); }
    .phase.requested.on { background: var(--warn); border-color: var(--warn); }
    .phase.not-requested.on { background: var(--bad); border-color: var(--bad); }
    .phase.cash.on { background: var(--text-2); border-color: var(--text-2); }
    button.tile:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    button.tile.alert { border-color: var(--bad); }
    button.tile.on { border-color: var(--accent); background: var(--accent-soft); box-shadow: 0 0 0 1px var(--accent); }
    .tile strong { font-size: 24px; letter-spacing: -.02em; font-variant-numeric: tabular-nums; }
    .tile .of { font-size: 13px; font-weight: 500; color: var(--text-3); letter-spacing: 0; margin-left: 4px; }
    .tile .sub { display: flex; flex-wrap: wrap; gap: 0 8px; }
    .tile .waiting { color: var(--warn); font-weight: 600; }
    .tile .held { color: var(--bad); font-weight: 600; }
    .empty { margin: 0; padding: 12px 14px; border-radius: var(--radius-sm); background: var(--surface-2); color: var(--text-2); }
    ul.jr-list { list-style: none; margin: 0; padding: 0; display: grid; gap: 8px; }
    li.jr { display: grid; grid-template-columns: minmax(200px, 270px) 1fr; gap: 18px; align-items: center; padding: 10px 14px; cursor: pointer;
            border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface-solid); transition: background var(--fast), border-color var(--fast); }
    li.jr:hover { background: var(--surface-hover); border-color: var(--border-strong); }
    li.jr:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .who { display: flex; flex-direction: column; gap: 1px; min-width: 0; }
    .who strong { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .who .chip { align-self: flex-start; margin: 2px 0; }
    .proc { color: var(--accent-strong); font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .graph { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .wait { color: var(--text-2); padding-left: 4px; }
    .wait.late { color: var(--bad); font-weight: 600; }
    .pager { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; margin-top: 12px; }
    .pager .grow { flex: 1; }
    .pager button:disabled { opacity: .45; cursor: default; }
    @media (max-width: 760px) { li.jr { grid-template-columns: 1fr; gap: 8px; } }
    /* Loading state of one section */
    section.stale > * { opacity: .55; transition: opacity .2s; }
    .small-btn { margin-left: 8px; padding: 2px 10px; font-size: 12.5px; }
    .skel { display: grid; gap: 10px; }
    .skel-line, .skel-block { border-radius: var(--radius-sm); background: linear-gradient(90deg, var(--surface-2) 25%, var(--border) 50%, var(--surface-2) 75%);
                              background-size: 200% 100%; animation: shimmer 1.3s ease-in-out infinite; }
    .skel-line { height: 14px; }
    .skel-line.w40 { width: 40%; }
    .skel-block { height: 56px; }
    .skel-note { display: inline-flex; align-items: center; gap: 8px; margin: 0; }
    .spinner { width: 12px; height: 12px; border-radius: 50%; border: 2px solid var(--border-strong); border-top-color: var(--accent); animation: spin .8s linear infinite; display: inline-block; }
    @keyframes shimmer { from { background-position: 200% 0; } to { background-position: -200% 0; } }
    @keyframes spin { to { transform: rotate(360deg); } }
    @media (prefers-reduced-motion: reduce) { .skel-line, .skel-block, .spinner { animation: none; } }
  `,
})
export class DashboardPage {
  private api = inject(Api);
  viewing = inject(Viewing);

  period = inject(Period);
  /** Doctor, period and settings: a quick request, logged on the server as a dashboard view. */
  head = new Section<DashboardHeader>();
  patients = new Section<PatientList>();
  /** Missed opportunities, as of now (not the period's): the count and how many patients were never contacted. */
  missed = new Section<MissedOpportunities>();
  /** The day each doctor's missed opportunities alert was closed (local date), kept in the browser: closed, it stays hidden that day. */
  private static readonly MISSED_CLOSED_KEY = 'ortracker.missedClosed';
  private missedClosedOn = signal<Record<string, string>>(DashboardPage.readMissedClosed());
  /** The alert was closed today for the doctor being viewed. */
  missedClosed = computed(() => {
    const id = this.viewing.doctor()?.doctorId;
    return id != null && this.missedClosedOn()[id] === DashboardPage.today();
  });

  closeMissed(): void {
    const id = this.viewing.doctor()?.doctorId;
    if (id == null) return;
    const today = DashboardPage.today();
    // Only today's entries are kept: earlier days no longer hide anything.
    const next: Record<string, string> = Object.fromEntries(
      Object.entries({ ...this.missedClosedOn(), [id]: today } as Record<string, string>).filter(([, d]) => d === today));
    this.missedClosedOn.set(next);
    try { localStorage.setItem(DashboardPage.MISSED_CLOSED_KEY, JSON.stringify(next)); } catch { /* storage unavailable */ }
  }

  /** Today as yyyy-mm-dd in the browser's time zone. */
  private static today(): string {
    const d = new Date();
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  }

  private static readMissedClosed(): Record<string, string> {
    try { return JSON.parse(localStorage.getItem(DashboardPage.MISSED_CLOSED_KEY) ?? '{}') ?? {}; } catch { return {}; }
  }
  private router = inject(Router);
  readonly Math = Math;
  page = signal(1);
  readonly PAGE_SIZE = DashboardCache.PAGE_SIZE;

  hd = () => this.head.data();
  periodText = () => { const h = this.head.data(); return h ? `${h.from} to ${h.to}` : ''; };
  /** A section's data once the header (settings, period) is in too. */
  ready = <T,>(sec: Section<T>): T | null => (this.head.data() ? sec.data() : null);

  private readonly all = [this.head, this.patients, this.missed];
  private cache = inject(DashboardCache);
  private missedStore = inject(MissedStore);
  /** The doctor and period the data is for: the cache's scope. */
  private scope(): string {
    return DashboardCache.scope(this.viewing.doctor()?.doctorId, this.period.range());
  }
  /** The funnel tile that filters the list (null: every patient). */
  filter = signal<JourneyMilestone | null>(null);
  /** The part of the Planned or Claims tile that filters the list (null: none). */
  part = signal<TilePart | null>(null);
  /** The tiles, kept on screen while the list reloads. */
  milestones = signal<JourneyMilestone[] | null>(null);
  /** The plain count (surgeries planned, cancelled), shown until the tiles are in: it needs the list query only, so it comes first. */
  planned = signal<{ total: number; cancelled: number } | null>(null);
  /** Why the tiles could not be read (the list may still be shown). */
  tilesError = signal<string | null>(null);
  /** The scope whose surgery-order list was already put in open-first order once the tiles came: once only, never in a loop. */
  private reordered: string | null = null;

  constructor() {
    // Load again whenever the admin switches to another doctor.
    effect(() => {
      const doctor = this.viewing.doctor();
      untracked(() => {
        this.all.forEach(s => s.reset());
        this.resetTiles();
        // Back on the dashboard for the same doctor and period: the tile, part and page left, else everyone from page 1.
        const v = this.cache.view;
        const same = !!v && v.scope === this.scope();
        this.filter.set(same ? v!.filter : null);
        this.part.set(same ? v!.part : null);
        this.page.set(same ? v!.page : 1);
        if (doctor) this.load();
      });
    });
    // Remember the tile, part and page, to come back to them.
    effect(() => {
      const view = { filter: this.filter(), part: this.part(), page: this.page() };
      untracked(() => { if (this.viewing.doctor()) this.cache.view = { scope: this.scope(), ...view }; });
    });
    // When the period changes, the header and the tiles load again (the first run is the load above).
    let first = true;
    effect(() => {
      this.period.range();
      if (first) { first = false; return; }
      untracked(() => {
        if (!this.viewing.doctor()) return;
        this.loadHead();
        this.page.set(1);
        this.filter.set(null);
        this.part.set(null);
        this.resetTiles();
        this.loadTilesAndList();
      });
    });
  }

  /** Every section at once, each on its own request, so each shows as soon as its own data is in. */
  load(): void {
    this.loadHead();
    this.loadTilesAndList();
    // Missed opportunities (the default period): kept from Missed opportunities or the background preload, shown at once, refreshed quietly.
    const doctorId = this.viewing.doctor()?.doctorId;
    if (!doctorId) return;
    const kept = this.missedStore.cached(doctorId);
    if (kept) this.missed.show(kept.data);
    if (!kept?.fresh) void this.missed.load(() => this.missedStore.fetch(doctorId), !!kept);
  }

  private resetTiles(): void { this.milestones.set(null); this.planned.set(null); this.tilesError.set(null); }

  /**
   * The count, the list and the tiles at once, each on its own request, so none waits for another:
   * - the count (Planned, cancelled) reads the list query only: it shows first;
   * - the list (quick) reads the page's rows only, in surgery order while the tiles are still being built;
   * - the tiles need every patient's journey steps, the slow read. Once in, a list shown in surgery order is put in open-first order.
   * The server reads the list query once for all three.
   */
  private loadTilesAndList(): void {
    const kept = this.cache.get<JourneyMilestone[]>(DashboardCache.tilesKey(this.scope()));
    if (kept) this.milestones.set(kept.data);
    this.reload('patients');
    if (kept?.fresh) return;
    if (!kept) this.loadCounts();
    this.loadTiles();
  }

  /** The plain count, until the tiles come. */
  private loadCounts(): void {
    const scope = this.scope();
    this.get<PatientList>('patients', true, { tab: 'all', counts: 'true', page: 1, pageSize: 0 })
      .then(pl => { if (this.scope() === scope && !this.milestones()) this.planned.set({ total: pl.total, cancelled: pl.cancelled ?? 0 }); })
      .catch(() => { /* the tiles and the list show their own errors */ });
  }

  /** The tiles: every patient's journey steps (the slow read). */
  loadTiles(): void {
    const scope = this.scope();
    this.tilesError.set(null);
    this.cache.fetchOnce(DashboardCache.tilesKey(scope), () => this.get<PatientList>('patients', true, { tab: 'all', openFirst: 'true', page: 1, pageSize: 0 })
      .then(pl => { if (!pl.milestones) throw new Error('No tiles.'); return pl.milestones; }))
      .then(ms => {
        if (this.scope() !== scope) return; // not after a switch to another doctor or period
        this.milestones.set(ms);
        this.reorder();
      })
      .catch(e => { if (this.scope() === scope && !this.milestones()) this.tilesError.set(toApiError(e).message); });
  }

  /** The tiles are in and the list shown is in surgery order: ask for it again (quietly), now in open-first order. Once per scope. */
  private reorder(): void {
    const scope = this.scope();
    if (!this.milestones() || this.patients.data()?.order !== 'date' || this.reordered === scope) return;
    this.reordered = scope;
    this.reload('patients');
  }

  /**
   * The header (doctor, period, settings). Asked for on every visit, quietly when kept from an earlier one: the server logs each
   * dashboard view from this request.
   */
  private loadHead(): void {
    const key = DashboardCache.headKey(this.scope());
    const kept = this.cache.get<DashboardHeader>(key);
    if (kept) this.head.show(kept.data);
    void this.head.load(() => this.get<DashboardHeader>('dashboard', true), !!kept)
      .then(d => { if (d) this.cache.set(key, d); });
  }

  reload(key: SectionKey): void {
    switch (key) {
      case 'patients': {
        const milestone = this.filter()?.id;
        const part = this.part();
        // A part of any tile: "tile:part" (Planned by phase, Claims by claim state, a step tile by the step's status).
        const partParam: Record<string, string> = part ? { part: `${part.tile}:${part.id}` } : {};
        const page = this.page();
        // Kept from earlier: shown at once; asked for again in the background only once it is older than a minute.
        const key = DashboardCache.listKey(this.scope(), milestone, part ? `${part.tile}:${part.id}` : null, page);
        const kept = this.cache.get<PatientList>(key);
        // A list kept in surgery order (the quick one) is asked for again once the tiles are in.
        const sorted = kept?.data.order !== 'date' || !this.milestones();
        if (kept) {
          this.patients.show(kept.data);
          if (kept.data.milestones) this.milestones.set(kept.data.milestones);
          if (kept.fresh && sorted) break;
        }
        // In-progress journeys first; the answer carries the funnel of every patient in the period (the tiles). With no tile picked,
        // quick: while every patient's steps are still being read, the page comes at once in surgery order.
        const quick: Record<string, string> = !milestone && !part ? { quick: 'true' } : {};
        void this.patients.load(() => this.cache.fetchOnce(key, () => this.get<PatientList>('patients', true,
            { tab: 'all', openFirst: 'true', page, pageSize: this.PAGE_SIZE, ...(milestone ? { milestone } : {}), ...partParam, ...quick })), !!kept)
          .then(pl => { // only a load still current
            if (!pl) return;
            if (pl.milestones) this.milestones.set(pl.milestones);
            if (!this.milestones() && !milestone && !part) this.planned.set({ total: pl.total, cancelled: this.planned()?.cancelled ?? 0 });
            this.reorder();
          });
        break;
      }
    }
  }

  private get<T>(path: string, withPeriod: boolean, extra: Record<string, string | number> = {}): Promise<T> {
    const doctor = this.viewing.doctor();
    if (!doctor) return Promise.reject(new Error('Pick a doctor first.'));
    const params = { ...(withPeriod ? { doctorId: doctor.doctorId, ...this.period.range() } : { doctorId: doctor.doctorId }), ...extra };
    return firstValueFrom(this.api.get<T>(path, params));
  }

  goPage(n: number): void { this.page.set(Math.max(1, n)); this.reload('patients'); }

  open(p: PatientRow): void {
    void this.router.navigate(['/journey'], { queryParams: { reservation: p.reservationId, patient: p.patientId, admission: p.admissionNo } });
  }

  /** The first procedure of the reservation, and how many more. */
  firstProcedure(p: PatientRow): string {
    // "CODE - Name; CODE - Name", as the Patients page reads it; the name only.
    const list = (p.procedures ?? '').split(';').map(x => x.trim()).filter(Boolean).map(x => (x.indexOf(' - ') > 0 ? x.slice(x.indexOf(' - ') + 3).trim() : x));
    if (list.length === 0) return 'Procedure not recorded';
    return list.length > 1 ? `${list[0]} +${list.length - 1} more` : list[0];
  }

  when(p: PatientRow): string {
    if (!p.orDate) return 'OR date not set';
    return `${fmtDate(p.orDate, true)}${p.orTime ? ' ' + fmtTime(p.orTime) : ''}`;
  }

  /** A tile: list the patients its number counts; the same tile again, or Planned, shows everyone. */
  pick(m: JourneyMilestone): void {
    this.part.set(null);
    this.filter.set(m.id === 'planned' || this.filter()?.id === m.id ? null : m);
    this.page.set(1);
    this.reload('patients');
  }

  /** The parts that count as done on each tile: completed surgeries, claims settled (approved, or cash), a step done. */
  private static readonly DONE_PARTS: Record<string, string[]> = { planned: ['completed'], claim: ['cash', 'approved'] };

  /** Every patient of the tile is done: the tile says "All done" instead of listing parts with nothing in them. */
  allDone(m: JourneyMilestone): boolean {
    if (!m.phases?.length || m.total === 0) return false;
    const done = DashboardPage.DONE_PARTS[m.id] ?? ['done'];
    return m.phases.filter(p => done.includes(p.id)).reduce((n, p) => n + p.count, 0) === m.total;
  }

  isOn = (m: JourneyMilestone) => this.filter()?.id === m.id;

  /** The main part of a tile with parts: Planned is on when nothing filters the list, Claims when it is the tile picked. */
  isMainOn = (m: JourneyMilestone) => (m.id === 'planned' ? !this.filter() && !this.part() : this.isOn(m));

  /** Planned: every patient, no filter. */
  showAll(): void { this.filter.set(null); this.part.set(null); this.page.set(1); this.reload('patients'); }

  isPart = (m: JourneyMilestone, ph: JourneyPhase) => this.part()?.tile === m.id && this.part()?.id === ph.id;

  /** A part of the Planned or Claims tile: just those patients; the same part again shows everyone. */
  pickPart(m: JourneyMilestone, ph: JourneyPhase): void {
    this.filter.set(null);
    this.part.set(this.isPart(m, ph) ? null : { tile: m.id, id: ph.id, label: ph.label });
    this.page.set(1);
    this.reload('patients');
  }

}
