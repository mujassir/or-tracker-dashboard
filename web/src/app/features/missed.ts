import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { MissedCase, MissedOpportunities } from '../core/models';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtTime } from '../shared/format';
import { StageStrip } from '../shared/stage-strip';

type ContactFilter = 'all' | 'none' | 'no-response' | 'responded';

/**
 * Missed opportunities: the doctor's surgery requests that never led to surgery, grouped by where each stopped (no OT booking, no
 * approval request, the insurer, never booked in the OR, cancelled...), with the OR coordinator's contacts with the patient.
 */
@Component({
  selector: 'v-missed',
  imports: [RouterLink, StageStrip],
  template: `
    <div class="head">
      <div>
        <h1>Missed opportunities</h1>
        @if (viewing.doctor(); as d) {
          <p class="muted">Surgery <strong>{{ d.name }}</strong> requested that never happened, and nothing is booked ahead.</p>
        }
      </div>
      @if (viewing.doctor()) {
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
      }
    </div>

    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else {
      @if (error()) { <p class="notice bad" role="alert">{{ error() }} <button type="button" class="btn sm" (click)="load()">Try again</button></p> }

      @if (busy()) {
        <!-- Loading (the first time, or another period): a bar, then the shape of the page, not the previous period's numbers. -->
        <div class="bar" role="progressbar" aria-label="Loading missed opportunities"><span></span></div>
        <div class="skel" role="status" aria-live="polite">
          <p class="faint small skel-note"><span class="spinner" aria-hidden="true"></span>
            Loading requests of the last {{ lookbackLabel() }} from HIS… this can take a moment for a long period.</p>
          <div class="skel-grid">@for (i of [1,2,3,4,5,6,7,8,9]; track $index) { <div class="skel-tile"></div> }</div>
          <div class="skel-line w40"></div>
          @for (i of [1,2,3,4]; track $index) { <div class="skel-block"></div> }
        </div>
      } @else if (data(); as d) {
        <!-- Where the requests stopped, in the order of the pathway. A stage filters the list; one with nobody in it cannot be picked. -->
        <div class="stages" role="group" aria-label="Where the requests stopped">
          <button type="button" class="stage all" [class.on]="!stage()" [attr.aria-pressed]="!stage()" (click)="stage.set(null)">
            <span class="n">{{ d.cases.length }}</span><span class="lbl">All missed</span>
          </button>
          @for (s of d.stages; track s.id) {
            <button type="button" class="stage" [class.on]="stage() === s.id" [attr.aria-pressed]="stage() === s.id" [disabled]="s.count === 0"
                    [title]="s.hint" (click)="stage.set(stage() === s.id ? null : s.id)">
              <span class="n">{{ s.count }}</span><span class="lbl">{{ s.label }}</span>
            </button>
          }
        </div>

        <div class="contacts" role="group" aria-label="Contact with the patient">
          @for (c of contactFilters(); track c.id) {
            <button type="button" class="cf" [class]="c.cls" [class.on]="contact() === c.id" [attr.aria-pressed]="contact() === c.id"
                    [disabled]="c.count === 0 && c.id !== 'all'" (click)="contact.set(c.id)">{{ c.label }}: <strong>{{ c.count }}</strong></button>
          }
        </div>

        <p class="faint">
          {{ rows().length }} of {{ d.cases.length }} request{{ d.cases.length === 1 ? '' : 's' }} ·
          requested {{ date(d.from) }} to {{ date(d.to) }}
          (at least {{ d.settings.staleDays }} days ago)
        </p>

        <!-- Each request as a row with its journey graph, as on the dashboard: the step it stopped at is red. A row opens the full
             journey: of its OR reservation, else of the request. -->
        @if (rows().length === 0) {
          <p class="empty">
            @if (d.cases.length === 0) { No missed opportunities: every surgery requested in this period went ahead or is booked. }
            @else { No request matches these filters. }
          </p>
        } @else {
          <ul class="jr-list" aria-label="Missed requests">
            @for (c of rows(); track c.admissionRequestNo) {
              <li class="jr" tabindex="0" role="link" [attr.aria-label]="'Open the journey of ' + (c.patientName || 'patient ' + c.patientId)"
                  (click)="openJourney(c)" (keyup.enter)="openJourney(c)">
                <div class="who">
                  <strong>{{ c.patientName || 'Patient ' + c.patientId }}</strong>
                  @if (c.stage === 'request-cancelled') { <span class="chip bad">Cancelled</span> }
                  @if (c.emergency) { <span class="chip bad">Emergency</span> }
                  <span class="faint small">MRN {{ c.mrn }}@if (c.ageYears !== null || c.sex) { · {{ c.ageYears ?? '—' }}{{ c.sex ? ', ' + c.sex : '' }} }@if (c.mobile) { · {{ c.mobile }} }</span>
                  <span class="proc small">{{ firstProcedure(c) }}</span>
                  <span class="faint small">Requested {{ date(c.requestDate) }} · {{ c.daysSince }} days ago</span>
                </div>
                <div class="graph">
                  <v-stage-strip [stages]="c.journey" />
                  <span class="stop small"><strong>{{ stageLabel(c.stage) }}:</strong> {{ c.detail }}
                    <span class="faint">· {{ c.payer === 'cash' ? 'Cash' : (c.insurer || 'Insured') }}@if (c.approval) { · {{ c.approval }} }</span></span>
                </div>
                <div class="ct">
                  @switch (c.contact.status) {
                    @case ('none') { <span class="chip bad">Not contacted</span> }
                    @case ('no-response') { <span class="chip warn">No response · {{ c.contact.count }} {{ c.contact.count === 1 ? 'try' : 'tries' }}</span> }
                    @default { <span class="chip info">Responded</span> }
                  }
                  @if (c.contact.feedback) { <span class="feedback small">“{{ c.contact.feedback }}”</span> }
                  @if (c.contact.last) {
                    <span class="faint small">Last: {{ date(c.contact.last) }}, {{ c.contact.lastType }}@if (c.contact.lastBy) { · {{ c.contact.lastBy }} }</span>
                  }
                  @if (c.contacts.length) {
                    <button type="button" class="btn sm" [attr.aria-expanded]="open() === c.admissionRequestNo"
                            (click)="toggle(c, $event)" (keyup.enter)="$event.stopPropagation()">
                      {{ open() === c.admissionRequestNo ? 'Hide' : 'Contacts' }} ({{ c.contacts.length }})
                    </button>
                  }
                </div>
                @if (open() === c.admissionRequestNo) {
                  <ol class="hist" [attr.aria-label]="'Contacts with ' + (c.patientName || 'the patient')" (click)="$event.stopPropagation()">
                    @for (h of c.contacts; track $index) {
                      <li [class.ok]="h.responded">
                        <span class="when nowrap">{{ date(h.at) }} {{ time(h.at) }}</span>
                        <span class="what"><strong>{{ h.type }}</strong>@if (h.coordinator) { · {{ h.coordinator }} } ·
                          {{ h.responded ? 'Patient responded' : 'No response' }}</span>
                        @if (h.feedback) { <span class="feedback">“{{ h.feedback }}”</span> }
                        @if (h.notes) { <span class="faint small">{{ h.notes }}</span> }
                      </li>
                    }
                  </ol>
                }
              </li>
            }
          </ul>
        }
      }
    }
  `,
  styles: `
    h1 { margin: 0 0 4px; }
    .head { display: flex; flex-wrap: wrap; gap: 12px; justify-content: space-between; align-items: flex-end; margin-bottom: 14px; }
    .look { display: flex; flex-direction: column; gap: 4px; }
    .look-lbl { font-size: 12.5px; color: var(--text-3); }
    .look .tabs { margin: 0; }
    .look .tabs button { display: inline-flex; align-items: center; gap: 6px; }
    /* Loading: an indeterminate bar, then the page's shape. */
    .bar { position: relative; height: 3px; margin: -6px 0 12px; overflow: hidden; border-radius: 3px; background: var(--accent-soft); }
    .bar span { position: absolute; top: 0; bottom: 0; width: 35%; border-radius: 3px; background: var(--accent); animation: slide 1.1s ease-in-out infinite; }
    .skel { display: grid; gap: 10px; }
    .skel-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 8px; margin-bottom: 4px; }
    .skel-tile, .skel-line, .skel-block { border-radius: var(--radius-sm); background: linear-gradient(90deg, var(--surface-2) 25%, var(--border) 50%, var(--surface-2) 75%);
                                          background-size: 200% 100%; animation: shimmer 1.3s ease-in-out infinite; }
    .skel-tile { height: 62px; }
    .skel-line { height: 14px; }
    .skel-line.w40 { width: 40%; }
    .skel-block { height: 76px; }
    .skel-note { display: inline-flex; align-items: center; gap: 8px; margin: 0; }
    .spinner { width: 12px; height: 12px; border-radius: 50%; border: 2px solid var(--border-strong); border-top-color: var(--accent);
               animation: spin .8s linear infinite; display: inline-block; flex: none; }
    @keyframes shimmer { from { background-position: 200% 0; } to { background-position: -200% 0; } }
    @keyframes spin { to { transform: rotate(360deg); } }
    @keyframes slide { from { left: -35%; } to { left: 100%; } }
    @media (prefers-reduced-motion: reduce) { .skel-tile, .skel-line, .skel-block, .spinner, .bar span { animation: none; } }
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
    .contacts { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 8px; }
    .cf { all: unset; box-sizing: border-box; cursor: pointer; padding: 5px 12px; border-radius: 999px; border: 1px solid var(--border);
          background: var(--surface-solid); font-size: 13px; font-weight: 600; color: var(--text-2); }
    .cf:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .cf:disabled { cursor: default; opacity: .5; }
    .cf.none { color: var(--bad); background: var(--bad-soft); border-color: color-mix(in srgb, var(--bad) 35%, transparent); }
    .cf.noresp { color: var(--warn); background: var(--warn-soft); border-color: color-mix(in srgb, var(--warn) 35%, transparent); }
    .cf.resp { color: var(--accent-strong); background: var(--accent-soft); border-color: color-mix(in srgb, var(--accent) 35%, transparent); }
    .cf.on { box-shadow: inset 0 0 0 2px currentColor; }
    .small { font-size: 12.5px; }
    .nowrap { white-space: nowrap; }
    /* The dashboard's journey rows, with the contact with the patient on the right. */
    ul.jr-list { list-style: none; margin: 0; padding: 0; display: grid; gap: 8px; }
    li.jr { display: grid; grid-template-columns: minmax(200px, 260px) 1fr minmax(170px, 210px); gap: 18px; align-items: center; padding: 10px 14px;
            border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface-solid); transition: background var(--fast), border-color var(--fast); }
    li.jr { cursor: pointer; }
    li.jr:hover { background: var(--surface-hover); border-color: var(--border-strong); }
    li.jr:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .who { display: flex; flex-direction: column; gap: 1px; min-width: 0; }
    .who strong { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .who .chip { align-self: flex-start; margin: 2px 0; }
    .proc { color: var(--accent-strong); font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .graph { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
    .stop { color: var(--text-2); padding-left: 4px; }
    .stop strong { color: var(--bad); }
    .ct { display: flex; flex-direction: column; align-items: flex-start; gap: 3px; min-width: 0; }
    .ct .btn { margin-top: 2px; }
    .feedback { font-style: italic; }
    .btn.sm { padding: 4px 10px; font-size: 12.5px; }
    ol.hist { grid-column: 1 / -1; cursor: default; }
    @media (max-width: 900px) { li.jr { grid-template-columns: 1fr; gap: 8px; } }
    .hist { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 6px; }
    .hist li { display: flex; flex-wrap: wrap; gap: 4px 12px; align-items: baseline; padding: 6px 10px; border-left: 3px solid var(--warn);
               background: var(--surface-solid); border-radius: 4px; }
    .hist li.ok { border-left-color: var(--good); }
    .hist .when { font-variant-numeric: tabular-nums; color: var(--text-2); font-size: 12.5px; }
    .empty { margin: 0; padding: 12px 14px; border-radius: var(--radius-sm); background: var(--surface-2); color: var(--text-2); }
  `,
})
export class MissedPage {
  private api = inject(Api);
  private router = inject(Router);
  viewing = inject(Viewing);

  /** Look back (days of requests). */
  readonly lookbacks = [
    { days: 30, label: '1M', title: 'Requested in the last month' },
    { days: 90, label: '3M', title: 'Requested in the last 3 months' },
    { days: 180, label: '6M', title: 'Requested in the last 6 months' },
    { days: 365, label: '1Y', title: 'Requested in the last year' },
  ];
  days = signal(30);
  data = signal<MissedOpportunities | null>(null);
  busy = signal(false);
  error = signal<string | null>(null);
  /** The stage that filters the list (null: every stage). */
  stage = signal<string | null>(null);
  contact = signal<ContactFilter>('all');
  /** The request whose contact history is open. */
  open = signal<number | null>(null);
  private seq = 0;

  /** The stage's requests (all stages without one), then the contact filter. */
  private inStage = computed(() => (this.data()?.cases ?? []).filter(c => !this.stage() || c.stage === this.stage()));
  rows = computed<MissedCase[]>(() => this.inStage().filter(c => this.contact() === 'all' || c.contact.status === this.contact()));
  /** The contact filters, counted within the stage picked. */
  contactFilters = computed(() => {
    const list = this.inStage();
    const n = (s: string) => list.filter(c => c.contact.status === s).length;
    return [
      { id: 'all' as const, label: 'All', cls: '', count: list.length },
      { id: 'none' as const, label: 'Not contacted', cls: 'none', count: n('none') },
      { id: 'no-response' as const, label: 'No response', cls: 'noresp', count: n('no-response') },
      { id: 'responded' as const, label: 'Responded', cls: 'resp', count: n('responded') },
    ];
  });

  constructor() {
    effect(() => {
      const doctorId = this.viewing.doctor()?.doctorId;
      untracked(() => {
        this.data.set(null);
        this.stage.set(null);
        this.contact.set('all');
        this.open.set(null);
        if (doctorId) void this.load();
      });
    });
    // A contact filter with nobody left in the picked stage goes back to all.
    effect(() => {
      const f = this.contactFilters().find(c => c.id === this.contact());
      if (f && f.count === 0 && f.id !== 'all') untracked(() => this.contact.set('all'));
    });
  }

  setDays(n: number): void {
    if (n === this.days()) return;
    this.days.set(n);
    void this.load();
  }

  async load(): Promise<void> {
    const doctor = this.viewing.doctor();
    if (!doctor) return;
    const seq = ++this.seq;
    this.busy.set(true); this.error.set(null);
    try {
      const d = await firstValueFrom(this.api.get<MissedOpportunities>('missed', { doctorId: doctor.doctorId, days: this.days() }));
      if (seq !== this.seq) return;
      this.data.set(d);
      if (this.stage() && !d.stages.some(s => s.id === this.stage() && s.count > 0)) this.stage.set(null);
    } catch (e) { if (seq === this.seq) this.error.set(toApiError(e).message); }
    finally { if (seq === this.seq) this.busy.set(false); }
  }

  /** The full journey: of the request's OR reservation, else of the request itself (it stopped before the OR). */
  openJourney(c: MissedCase): void {
    const target = c.reservationId ? { reservation: c.reservationId } : { request: c.admissionRequestNo };
    void this.router.navigate(['/journey'], { queryParams: { ...target, patient: c.patientId, admission: c.admissionNo } });
  }

  /** Opens or closes the request's contact history (without opening the journey). */
  toggle(c: MissedCase, e: Event): void {
    e.stopPropagation();
    this.open.set(this.open() === c.admissionRequestNo ? null : c.admissionRequestNo);
  }

  /** The first procedure (else the diagnosis), and how many more, as the dashboard shows it. */
  firstProcedure(c: MissedCase): string {
    const list = (c.procedures ?? '').split(';').map(x => x.trim()).filter(Boolean).map(x => (x.indexOf(' - ') > 0 ? x.slice(x.indexOf(' - ') + 3).trim() : x));
    if (list.length === 0) return c.diagnosis || 'Procedure not recorded';
    return list.length > 1 ? `${list[0]} +${list.length - 1} more` : list[0];
  }

  /** "month", "3 months"... of the tab picked. */
  lookbackLabel = () => ({ 30: 'month', 90: '3 months', 180: '6 months', 365: 'year' } as Record<number, string>)[this.days()] ?? `${this.days()} days`;

  stageLabel = (id: string) => this.data()?.stages.find(s => s.id === id)?.label ?? id;
  /** "Mon 23 Nov", with the year when it is not this year ("Sun 14 Dec 2025"). */
  date = (v: string | null) => {
    const y = v ? Number(v.slice(0, 4)) : NaN;
    return fmtDate(v, true) + (y && y !== new Date().getFullYear() ? ` ${y}` : '');
  };
  time = fmtTime;
}
