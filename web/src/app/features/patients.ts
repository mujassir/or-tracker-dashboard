import { Component, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { PatientList, PatientRow, StageMarker } from '../core/models';
import { Period } from '../core/period';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtDateTime, fmtTime } from '../shared/format';

type Tab = 'all' | 'today' | 'upcoming' | 'in-hospital' | 'discharged';

const TABS: { id: Tab; label: string }[] = [
  { id: 'all', label: 'All' },
  { id: 'today', label: 'Today' },
  { id: 'upcoming', label: 'Upcoming' },
  { id: 'in-hospital', label: 'In hospital (post-op)' },
  { id: 'discharged', label: 'Discharged (30 days)' },
];

/** Issue #3: the doctor's surgical patients with a stage strip and time since the last step. */
@Component({
  selector: 'v-patients',
  imports: [FormsModule, RouterLink],
  template: `
    <div class="head">
      <div>
        <h1>Patients</h1>
        @if (viewing.doctor(); as d) {
          <p class="muted">Surgical patients of <strong>{{ d.name }}</strong>, with where each one is in the journey.</p>
        }
      </div>
    </div>

    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else {
      <div class="tabs" role="tablist" aria-label="Quick filters">
        @for (t of tabs; track t.id) {
          <button type="button" role="tab" [class.active]="tab() === t.id" [attr.aria-selected]="tab() === t.id" (click)="setTab(t.id)">{{ t.label }}</button>
        }
      </div>

      <form class="card filters" (submit)="$event.preventDefault(); load()">
        <label class="field">Theatre
          <select name="theatre" [ngModel]="theatre()" (ngModelChange)="theatre.set($event)">
            <option value="">All theatres</option>
            @for (t of data()?.theatres ?? []; track t) { <option [value]="t">{{ t }}</option> }
          </select>
        </label>
        <label class="field">Stage
          <select name="stage" [ngModel]="stage()" (ngModelChange)="stage.set($event)">
            <option value="">Any stage</option>
            @for (s of stageOptions; track s.id) { <option [value]="s.id">{{ s.label }}</option> }
          </select>
        </label>
        <label class="field check"><input type="checkbox" name="emergency" [ngModel]="emergency()" (ngModelChange)="emergency.set($event)" /> Emergency only</label>
        <label class="field grow">Search <input type="search" name="q" [ngModel]="query()" (ngModelChange)="query.set($event)" placeholder="MRN or name" /></label>
        <button class="btn primary" type="submit" [disabled]="busy()">{{ busy() ? 'Loading…' : 'Show' }}</button>
      </form>

      @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }

      @if (data(); as d) {
        <p class="faint">{{ d.patients.length }} patient{{ d.patients.length === 1 ? '' : 's' }} · {{ d.from }} to {{ d.to }}</p>
        <div class="list">
          @for (p of d.patients; track p.reservationId) {
            <article class="card patient" [class.warn]="p.waitWarning" (click)="open(p)" (keyup.enter)="open(p)" tabindex="0" role="link"
                     [attr.aria-label]="'Open journey for ' + (p.patientName || 'patient ' + p.patientId)">
              <header>
                <div>
                  <strong>{{ p.patientName || 'Patient ' + p.patientId }}</strong>
                  <span class="faint"> · MRN {{ p.mrn || p.patientId }}</span>
                  @if (p.ageYears !== null || p.sex) {
                    <span class="faint"> · {{ p.ageYears ?? '—' }}{{ p.sex ? ', ' + p.sex : '' }}</span>
                  }
                  <div class="muted small">{{ p.procedures || 'Procedure not recorded' }}</div>
                </div>
                <div class="meta">
                  <span>{{ date(p.orDate) }} {{ time(p.orTime) }}</span>
                  <span class="faint">{{ p.theatre || 'Theatre not recorded' }}</span>
                  @if (p.emergency) { <span class="chip bad">Emergency</span> }
                  @else if (p.priority) { <span class="chip info">{{ p.priority }}</span> }
                </div>
              </header>

              <div class="strip" role="list" aria-label="Journey stages">
                @for (s of p.stages; track s.id) {
                  <div class="mark" role="listitem" [class]="s.status" [title]="tip(s)">
                    <span class="dot" aria-hidden="true"></span>
                    <span class="lbl">{{ short(s.id) }}</span>
                  </div>
                }
              </div>

              <footer>
                <span [class.warn]="p.waitWarning" [class.muted]="!p.waitWarning">{{ p.waitText || '—' }}</span>
                <a class="btn" routerLink="/journey" [queryParams]="{ reservation: p.reservationId, patient: p.patientId, admission: p.admissionNo }"
                   (click)="$event.stopPropagation()">Open journey</a>
              </footer>
            </article>
          } @empty {
            <div class="card"><p class="empty">No surgical patients match these filters.</p></div>
          }
        </div>
      } @else if (busy()) {
        <p class="muted">Loading from HIS…</p>
      }
    }
  `,
  styles: `
    h1 { margin: 0 0 4px; }
    .head { margin-bottom: 12px; }
    .filters { display: flex; flex-wrap: wrap; gap: 12px; align-items: flex-end; margin-bottom: 16px; }
    .filters .grow { flex: 1; min-width: 180px; }
    .filters .check { flex-direction: row; align-items: center; gap: 8px; padding-bottom: 8px; }
    .list { display: grid; gap: 12px; }
    .patient { cursor: pointer; display: grid; gap: 12px; transition: border-color .15s, box-shadow .15s; }
    .patient:hover, .patient:focus-visible { border-color: var(--accent); box-shadow: var(--shadow); outline: none; }
    .patient.warn { border-color: var(--warn); }
    header { display: flex; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
    .meta { display: flex; flex-direction: column; align-items: flex-end; gap: 4px; text-align: right; font-size: 13px; }
    .small { font-size: 12.5px; }
    /* 15 steps: an even grid with a line behind the dots, so it fits a card without scrolling. */
    .strip { display: grid; grid-template-columns: repeat(15, minmax(0, 1fr)); padding: 4px 0; position: relative; }
    .strip::before { content: ''; position: absolute; left: 3%; right: 3%; top: 10px; height: 2px; background: var(--border); }
    .mark { display: flex; flex-direction: column; align-items: center; gap: 4px; min-width: 0; position: relative; }
    .dot { width: 12px; height: 12px; position: relative; border-radius: 50%; border: 2px solid var(--border-strong); background: var(--surface-2); }
    .mark.done .dot { background: var(--good); border-color: var(--good); }
    .mark.pending .dot { background: var(--warn); border-color: var(--warn); }
    .mark.missing .dot { background: var(--surface-2); border-style: dashed; }
    .lbl { font-size: 9.5px; color: var(--text-3); text-transform: uppercase; text-align: center; line-height: 1.15; overflow-wrap: anywhere; }
    footer { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; }
    footer .warn { color: var(--warn); font-weight: 600; }
    .empty { margin: 0; padding: 12px 14px; border-radius: var(--radius-sm); background: var(--surface-2); color: var(--text-2); }
    @media (max-width: 640px) {
      .meta { align-items: flex-start; text-align: left; }
      .strip { overflow-x: auto; grid-template-columns: repeat(15, 40px); }
      .lbl { font-size: 9px; }
    }
  `,
})
export class PatientsPage {
  private api = inject(Api);
  private router = inject(Router);
  viewing = inject(Viewing);

  tabs = TABS;
  /** The OR flow, as the API's OrFlow.Steps. */
  stageOptions = [
    { id: 'request-doctor', label: 'Admission request doctor', short: 'Req Dr' },
    { id: 'admission-request', label: 'Admission request', short: 'Request' },
    { id: 'procedure', label: 'OR surgery procedure', short: 'Proc' },
    { id: 'booking-request', label: 'OT booking request', short: 'Book' },
    { id: 'approval', label: 'Approval status', short: 'Apprv' },
    { id: 'admitted', label: 'Patient admitted', short: 'Admit' },
    { id: 'or-scheduled', label: 'OR scheduled', short: 'Sched' },
    { id: 'or-doctor', label: 'OR doctor', short: 'OR Dr' },
    { id: 'or-confirmed', label: 'OR confirmed', short: 'Conf' },
    { id: 'anaesthesia-eval', label: 'Anaesthesia evaluation', short: 'Anaes' },
    { id: 'or-labs', label: 'OR lab results', short: 'Labs' },
    { id: 'or-arrived', label: 'OR arrived', short: 'Arrive' },
    { id: 'or-started', label: 'OR started', short: 'Start' },
    { id: 'or-ended', label: 'OR ended', short: 'End' },
    { id: 'postop-note', label: 'Post-operative note', short: 'Note' },
  ];

  period = inject(Period);
  tab = signal<Tab>('all');
  theatre = signal('');
  stage = signal('');
  emergency = signal(false);
  query = signal('');
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<PatientList | null>(null);

  constructor() {
    effect(() => {
      const doctor = this.viewing.doctor();
      untracked(() => {
        this.data.set(null);
        if (doctor) void this.load();
      });
    });
    // And when the period in the header changes (the first run is the load above).
    let first = true;
    effect(() => {
      this.period.range();
      if (first) { first = false; return; }
      untracked(() => void this.load());
    });
  }

  setTab(t: Tab): void {
    this.tab.set(t);
    void this.load();
  }

  async load(): Promise<void> {
    const doctor = this.viewing.doctor();
    if (!doctor) return;
    this.busy.set(true); this.error.set(null);
    const range = this.period.range();
    try {
      const d = await firstValueFrom(this.api.get<PatientList>('patients', {
        doctorId: doctor.doctorId, ...range, tab: this.tab(),
        theatre: this.theatre() || undefined, stage: this.stage() || undefined,
        emergency: this.emergency() || undefined, q: this.query() || undefined,
      }));
      if (this.viewing.doctor()?.doctorId === doctor.doctorId && this.period.range() === range) this.data.set(d);
    } catch (e) { this.error.set(toApiError(e).message); }
    finally { this.busy.set(false); }
  }

  open(p: PatientRow): void {
    void this.router.navigate(['/journey'], { queryParams: { reservation: p.reservationId, patient: p.patientId, admission: p.admissionNo } });
  }

  date = (v: string | null) => fmtDate(v, true);
  time = fmtTime;
  tip = (s: StageMarker) => {
    const bits = [s.label, s.status, s.when ? fmtDateTime(s.when) : null, s.who, s.detail].filter(Boolean);
    return bits.join(' · ');
  };
  short = (id: string) => this.stageOptions.find(s => s.id === id)?.short ?? id;
}
