import { Component, effect, inject, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { DashboardHeader, JourneyMilestone, JourneyPhase, PatientList, PatientRow } from '../core/models';
import { Period } from '../core/period';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtTime } from '../shared/format';
import { StageStrip } from '../shared/stage-strip';

/** One part of the dashboard, read from HIS on its own request so a slow query holds up only its own section. */
class Section<T> {
  readonly data = signal<T | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  private seq = 0;

  /** Loads the section; a response that arrives after a newer load (or a reset) is ignored. Keeps the old data on screen while it reloads. */
  async load(fetch: () => Promise<T>): Promise<void> {
    const mine = ++this.seq;
    this.loading.set(true); this.error.set(null);
    try {
      const d = await fetch();
      if (mine === this.seq) this.data.set(d);
    } catch (e) {
      if (mine === this.seq) { this.error.set(toApiError(e).message); this.data.set(null); }
    } finally {
      if (mine === this.seq) this.loading.set(false);
    }
  }

  reset(): void { this.seq++; this.data.set(null); this.loading.set(false); this.error.set(null); }
}

type SectionKey = 'patients';

/**
 * The doctor's landing dashboard (issue #1): the journey funnel of the period's surgical patients as tiles (a tile filters the list),
 * then each patient's journey graph, in-progress journeys first. Read from HIS.
 */
@Component({
  selector: 'v-dashboard',
  imports: [RouterLink, NgTemplateOutlet, StageStrip],
  template: `
    <div class="head">
      <div>
        <h1>Dashboard</h1>
      </div>
    </div>

    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else {
      @if (head.error()) {
        <p class="notice bad" role="alert">{{ head.error() }} <button type="button" class="btn small-btn" (click)="load()">Try again</button></p>
      } @else {
        <!-- The journey funnel: of the period's patients, how many reached each milestone. A tile filters the list to those not past it. -->
        @if (milestones(); as ms) {
          <section class="counts" aria-label="Patient journey milestones" [class.stale]="patients.loading()">
            <div class="grid tiles four">
              @for (m of ms; track m.id) {
                @if (m.phases; as phases) {
                  <!-- Planned: everyone, split by where the surgery stands; each part filters the list. -->
                  <div class="tile planned" [class.on]="!filter() && !phase()">
                    <button type="button" class="tile-main" [attr.aria-pressed]="!filter() && !phase()" [attr.title]="m.hint + '. Click: every patient.'" (click)="showAll()">
                      <span class="faint">{{ m.label }}</span>
                      <strong class="val">{{ m.reached }}</strong>
                    </button>
                    <span class="small phases">
                      @for (ph of phases; track ph.id) {
                        <button type="button" class="phase" [class]="ph.id" [class.on]="phase() === ph.id" [class.zero]="ph.count === 0"
                                [attr.aria-pressed]="phase() === ph.id" [attr.title]="ph.hint + '. Click: just these patients.'" (click)="pickPhase(ph)">
                          {{ ph.count }} {{ ph.label }}</button>
                      }
                    </span>
                  </div>
                } @else {
                <button type="button" class="stat tile" [class.on]="isOn(m)" [class.alert]="m.held > 0" [attr.aria-pressed]="isOn(m)"
                        [attr.title]="m.hint + (m.stage ? '. Click: the patients not past this step.' : '. Click: every patient.')" (click)="pick(m)">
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
        } @else if (!patients.error()) {
          <ng-container *ngTemplateOutlet="skeleton; context: { rows: [1], label: 'the journey milestones' }" />
        }

        <!-- Each surgery as a row with its journey graph; a row opens the full journey. -->
        <section class="journeys" aria-label="Patient journeys" [attr.aria-busy]="patients.loading()" [class.stale]="patients.loading() && patients.data()">
          @if (patients.error()) {
            <ng-container *ngTemplateOutlet="failed; context: { msg: patients.error(), key: 'patients' }" />
          } @else if (ready(patients); as pl) {
            @if (pl.patients.length === 0) {
              <p class="empty">@if (filter(); as f) { Every patient is past “{{ f.label }}”. } @else if (phase(); as ph) { No {{ ph }} surgery in this period. } @else { No surgical patient in this period. }</p>
            } @else {
              <ul class="jr-list">
                @for (p of pl.patients; track p.reservationId) {
                  <li class="jr" tabindex="0" role="link" [attr.aria-label]="'Open the journey of ' + (p.patientName || 'patient ' + p.patientId)"
                      (click)="open(p)" (keyup.enter)="open(p)">
                    <div class="who">
                      <strong>{{ p.patientName || 'Patient ' + p.patientId }}</strong>
                      @if (p.emergency) { <span class="chip bad">Emergency</span> }
                      <span class="faint small">MRN {{ p.mrn || p.patientId }}@if (p.ageYears !== null || p.sex) { · {{ p.ageYears ?? '—' }}{{ p.sex ? ', ' + p.sex : '' }} }</span>
                      <span class="proc small">{{ firstProcedure(p) }}</span>
                      <span class="faint small">{{ when(p) }}@if (p.theatre) { · {{ p.theatre }} }</span>
                    </div>
                    <div class="graph">
                      <v-stage-strip [stages]="p.stages" />
                      @if (p.waitText) { <span class="wait small" [class.late]="p.waitWarning">{{ p.waitText }}</span> }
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
    h1 { margin: 0 0 4px; }
    .head { margin-bottom: 16px; }
    .small { font-size: 12.5px; }
    .counts { margin-bottom: 16px; }
    button.tile { all: unset; box-sizing: border-box; cursor: pointer; display: flex; flex-direction: column; gap: 2px; padding: 12px 14px; min-width: 0;
                  border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface); box-shadow: var(--shadow-sm);
                  transition: border-color var(--fast), background var(--fast); }
    button.tile:hover { border-color: var(--border-strong); }
    /* The Planned tile: a button for everyone, and one per phase under it. */
    .tile.planned { display: flex; flex-direction: column; gap: 4px; padding: 12px 14px; min-width: 0; border: 1px solid var(--border); border-radius: var(--radius-sm);
                    background: var(--surface); box-shadow: var(--shadow-sm); }
    .tile.planned.on { border-color: var(--accent); background: var(--accent-soft); box-shadow: 0 0 0 1px var(--accent); }
    .tile-main { all: unset; cursor: pointer; display: flex; flex-direction: column; gap: 2px; border-radius: 6px; }
    .tile-main:focus-visible, .phase:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .phases { display: flex; flex-wrap: wrap; gap: 4px; }
    .phase { all: unset; cursor: pointer; padding: 1px 7px; border-radius: 999px; border: 1px solid var(--border); background: var(--surface-solid);
             font-weight: 600; white-space: nowrap; color: var(--text-2); }
    .phase:hover { border-color: var(--border-strong); }
    .phase.upcoming { color: var(--accent-strong); }
    .phase.overdue { color: var(--bad); }
    .phase.ongoing { color: var(--warn); }
    .phase.completed { color: var(--good); }
    .phase.zero { color: var(--text-3); font-weight: 500; }
    .phase.on { color: #fff; background: var(--accent); border-color: var(--accent); }
    .phase.overdue.on { background: var(--bad); border-color: var(--bad); }
    .phase.ongoing.on { background: var(--warn); border-color: var(--warn); }
    .phase.completed.on { background: var(--good); border-color: var(--good); }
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
  private router = inject(Router);
  readonly Math = Math;
  page = signal(1);
  readonly PAGE_SIZE = 10;

  hd = () => this.head.data();
  periodText = () => { const h = this.head.data(); return h ? `${h.from} to ${h.to}` : ''; };
  /** A section's data once the header (settings, period) is in too. */
  ready = <T,>(sec: Section<T>): T | null => (this.head.data() ? sec.data() : null);

  private readonly all = [this.head, this.patients];
  /** The funnel tile that filters the list (null: every patient). */
  filter = signal<JourneyMilestone | null>(null);
  /** The phase of the Planned tile that filters the list (null: no phase filter). */
  phase = signal<string | null>(null);
  /** The tiles, kept on screen while the list reloads. */
  milestones = signal<JourneyMilestone[] | null>(null);

  constructor() {
    // Load again whenever the admin switches to another doctor.
    effect(() => {
      const doctor = this.viewing.doctor();
      untracked(() => {
        this.all.forEach(s => s.reset());
        this.page.set(1);
        this.filter.set(null);
        this.phase.set(null);
        this.milestones.set(null);
        if (doctor) this.load();
      });
    });
    // When the period in the header changes, the header and the tiles load again (the first run is the load above).
    let first = true;
    effect(() => {
      this.period.range();
      if (first) { first = false; return; }
      untracked(() => {
        if (!this.viewing.doctor()) return;
        void this.head.load(() => this.get<DashboardHeader>('dashboard', true));
        this.page.set(1);
        this.filter.set(null);
        this.phase.set(null);
        this.reload('patients');
      });
    });
  }

  /** Every section at once, each on its own request, so each shows as soon as its own data is in. */
  load(): void {
    void this.head.load(() => this.get<DashboardHeader>('dashboard', true));
    this.reload('patients');
  }

  reload(key: SectionKey): void {
    switch (key) {
      case 'patients': {
        const stage = this.filter()?.stage;
        const phase = this.phase();
        // In-progress journeys first; the answer carries the funnel of every patient in the period (the tiles).
        void this.patients.load(async () => {
          const pl = await this.get<PatientList>('patients', true,
            { tab: 'all', openFirst: 'true', page: this.page(), pageSize: this.PAGE_SIZE, ...(stage ? { stage } : {}), ...(phase ? { phase } : {}) });
          if (pl.milestones) this.milestones.set(pl.milestones);
          return pl;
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

  /** A tile: filter the list to the patients not past its step; the same tile again, or Planned, shows everyone. */
  pick(m: JourneyMilestone): void {
    this.phase.set(null);
    this.filter.set(!m.stage || this.filter()?.id === m.id ? null : m);
    this.page.set(1);
    this.reload('patients');
  }

  isOn = (m: JourneyMilestone) => this.filter()?.id === m.id;

  /** Planned: every patient, no filter. */
  showAll(): void { this.filter.set(null); this.phase.set(null); this.page.set(1); this.reload('patients'); }

  /** A phase of the Planned tile: just those patients; the same phase again shows everyone. */
  pickPhase(ph: JourneyPhase): void {
    this.filter.set(null);
    this.phase.set(this.phase() === ph.id ? null : ph.id);
    this.page.set(1);
    this.reload('patients');
  }

}
