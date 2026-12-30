import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { Auth, erBoardName, isDoctor, toApiError } from '../core/auth';
import { ErJourney, ErPatient, ErStep } from '../core/er-models';
import { fmtDate, fmtDateTime, fmtMinutes, fmtTime } from '../shared/format';
import { injectOpenOrJourney } from '../shared/or-journey';

const OUTCOME: Record<ErPatient['outcome'], string> = {
  'in-er': 'In the ER', ward: 'Arrived on ward', or: 'Moved to OR', admitted: 'Admitted', discharged: 'Left the ER', unseen: 'Left without being seen',
};
const STATUS: Record<ErStep['status'], string> = { done: 'Done', now: 'Waiting', pending: 'To come', missing: 'Not recorded in HIS', none: 'Not needed' };

/** One patient's way through the ER (/er-journey?visit=): each step with its time and how long it took, to the ward or the OR, where the OR journey takes over. */
@Component({
  selector: 'v-er-journey',
  imports: [RouterLink],
  template: `
    <p class="back"><a routerLink="/er-board">← {{ board() }}</a></p>
    @if (error()) { <p class="notice bad" role="alert">{{ error() }} @if (visit()) { <button type="button" class="btn" (click)="load()">Try again</button> }</p> }
    @if (busy() && !data()) { <p class="card muted" role="status"><span class="v-spin" aria-hidden="true"></span> Loading from HIS…</p> }
    @if (data(); as d) {
      @let p = d.patient;
      <div class="head">
        <div>
          <h1>{{ p.name ?? 'Name not in HIS' }}</h1>
          <p class="muted">MRN {{ p.mrn }}{{ p.ageYears !== null ? ' · ' + p.ageYears + ' y' : '' }}{{ p.sex ? ' ' + p.sex : '' }} · {{ p.level ? 'Triage level ' + p.level : 'No triage level' }}{{ p.erBed ? ' · Bed ' + p.erBed : '' }} · {{ p.doctor ?? 'No ER doctor' }}</p>
        </div>
        <div class="state"><strong>{{ outcome[p.outcome] }}</strong><span class="muted">{{ mins(p.stayMinutes) }} {{ p.outcome === 'in-er' ? 'so far' : 'in the ER' }}</span></div>
      </div>
      @if (p.wait; as w) {
        <p class="notice" [class.bad]="w.tone === 'red'" [class.warn]="w.tone === 'amber'">Waiting for: <strong>{{ w.label }}</strong>, {{ mins(w.minutes) }} since {{ time(w.since) }}{{ w.targetMinutes !== null ? ' (target ' + mins(w.targetMinutes) + ')' : '' }}</p>
      }

      <section class="card"><h2>From arrival to {{ p.admitted ? 'the ward or OR' : 'leaving the ER' }}</h2>
        <ol class="steps">
          @for (s of p.steps; track s.id) {
            <li [class]="s.status" [class.red]="s.tone === 'red'" [class.dated]="days()[$index]">
              @if (days()[$index]; as day) { <span class="day">{{ day }}</span> }
              <span class="at" [class.none-yet]="!s.at">{{ s.at ? time(s.at) : status[s.status] }}</span>
              @if (s.minutes !== null) {
                <span class="took" [class.bad]="s.tone === 'red'" [class.warn]="s.tone === 'amber'">{{ mins(s.minutes) }} {{ from[s.id] }}{{ s.targetMinutes !== null ? ', target ' + mins(s.targetMinutes) : '' }}</span>
              }
              <span class="dot" aria-hidden="true"></span>
              <div class="body">
                <h3>{{ s.label }}</h3>
                @if (s.detail) { <p>{{ s.detail }}</p> }
                @if (s.who) { <p class="muted">{{ s.who }}</p> }
                @if (s.id === 'left' && p.orJourney) { <button type="button" class="btn" (click)="openOr(p)">Open the OR journey</button> }
              </div>
            </li>
          }
        </ol>
      </section>

      @if (d.consults.length) {
        <section class="card"><h2>Consults</h2>
          <div class="table-wrap"><table class="data">
            <thead><tr><th>Consultant</th><th>Clinic</th><th>Asked</th><th>Answered</th><th class="num">Took</th></tr></thead>
            <tbody>@for (c of d.consults; track $index) {
              <tr><td>{{ c.doctor ?? '—' }}</td><td>{{ c.clinic ?? '—' }}</td><td>{{ when(c.askedOn) }}</td><td>{{ c.answeredOn ? when(c.answeredOn) : c.pending ? 'Waiting' : 'No time in HIS' }}</td><td class="num">{{ mins(c.minutes) }}</td></tr>
            }</tbody>
          </table></div>
        </section>
      }
      <p class="faint small">Read from HIS at {{ time(d.readAt) }}. Lab tests and radiology are those ordered while the patient was in the ER.</p>
    }
  `,
  styles: `
    :host { display: block; }
    .small { font-size: 12.5px; } .back { margin-bottom: 10px; }
    .head { display: flex; flex-wrap: wrap; gap: 8px 16px; justify-content: space-between; align-items: flex-start; margin-bottom: 10px; }
    .state { display: flex; flex-direction: column; text-align: right; } .state strong { font-size: 16px; }
    .steps { list-style: none; margin: 0; padding: 0; }
    /* On the left (--w) the date, the time and how long the step took; then the dot and its line, and the step. */
    .steps { --w: 210px; --gap: 14px; }
    .steps li { position: relative; display: grid; grid-template-columns: var(--w) 18px minmax(0, 1fr); grid-template-rows: minmax(22px, auto) 1fr; gap: 0 var(--gap); padding-bottom: 20px; }
    .steps li.dated { grid-template-rows: 22px minmax(22px, auto) 1fr; }
    .took { grid-column: 1; text-align: right; font-size: 12.5px; line-height: 1.4; color: var(--text-2); font-variant-numeric: tabular-nums; } .took.bad { color: var(--bad); } .took.warn { color: var(--warn); }
    .steps li:last-child { padding-bottom: 0; }
    .day { grid-column: 1; height: 22px; font-size: 12.5px; font-weight: 600; color: var(--text-2); text-align: right; white-space: nowrap; }
    .at { grid-column: 1; text-align: right; font-size: 14px; font-weight: 650; line-height: 22px; font-variant-numeric: tabular-nums; }
    .steps li:not(:last-child)::before, .steps li.dated:not(:first-child)::after { content: ''; position: absolute; left: calc(var(--w) + var(--gap) + 8px); top: 20px; bottom: 0; width: 2px; background: var(--border-strong); }
    .steps li.dated:not(:last-child)::before { top: 42px; }
    /* The line goes on beside a new date. */
    .steps li.dated:not(:first-child)::after { top: 0; bottom: auto; height: 22px; }
    .steps li.done:not(:last-child)::before, .steps li.done + li.dated::after { background: var(--good); }
    .dot { width: 18px; height: 18px; margin-top: 2px; border-radius: 50%; border: 2px solid var(--border-strong); background: var(--surface); }
    .day, .at, .dot { grid-row: 1; } .body { grid-row: 1 / 3; } .took { grid-row: 2; } .dated > .at, .dated > .dot { grid-row: 2; } .dated > .body { grid-row: 2 / 4; } .dated > .took { grid-row: 3; }
    .at.none-yet { font-size: 13px; font-weight: 500; color: var(--text-3); } .now > .at.none-yet { font-weight: 650; color: var(--text); }
    .done .dot { background: var(--good); border-color: var(--good); box-shadow: inset 0 0 0 3px var(--surface); } .now .dot { border-color: var(--warn); background: var(--warn-soft); }
    .now.red .dot { border-color: var(--bad); background: var(--bad-soft); } .missing .dot { border-style: dashed; border-color: var(--text-3); } .none .dot { background: var(--surface-3); border-color: transparent; }
    h3 { font-size: 15px; margin: 0; } .body p { margin: 1px 0 0; font-size: 13.5px; } .body .btn { margin-top: 8px; }
    .pending h3, .none h3 { color: var(--text-3); }
    /* A phone has no room for it on the left: it goes under the step. */
    @media (max-width: 640px) {
      .steps { --w: 70px; --gap: 10px; } .steps li { grid-template-rows: auto auto; } .steps li.dated { grid-template-rows: 22px auto auto; }
      .steps li > .body { grid-row: 1; } .steps li > .took { grid-column: 3; text-align: left; } .steps li.dated > .body { grid-row: 2; } .state { text-align: left; }
    }
  `,
})
export class ErJourneyPage {
  private api = inject(Api);
  private auth = inject(Auth);
  openOr = injectOpenOrJourney();
  private seq = 0;

  mine = computed(() => isDoctor(this.auth.user()));
  board = computed(() => erBoardName(this.auth.user()));
  visit = signal<number | null>(null);
  data = signal<ErJourney | null>(null);
  busy = signal(false);
  error = signal<string | null>(null);

  /** The date beside a step: on the first step with a time, and again only where the date changes. */
  days = computed(() => {
    let last = '';
    return (this.data()?.patient.steps ?? []).map(s => {
      const day = s.at ? fmtDate(s.at, true) : last;
      const show = day !== last;
      last = day;
      return show ? day : null;
    });
  });

  readonly outcome = OUTCOME;
  readonly status = STATUS;
  readonly time = fmtTime;
  readonly when = fmtDateTime;
  readonly mins = fmtMinutes;
  /** What a step's minutes are counted from, as the server counts them. */
  readonly from: Record<ErStep['id'], string> = {
    arrival: '', triage: 'after arrival', doctor: 'after arrival', tests: 'from order to last result', consult: 'from asking to the last answer', decision: 'after the doctor',
    approval: 'after the decision', bed: 'after the decision', left: '',
  };

  constructor() {
    inject(ActivatedRoute).queryParamMap.pipe(takeUntilDestroyed()).subscribe(q => {
      const v = Number(q.get('visit'));
      this.visit.set(Number.isInteger(v) && v > 0 ? v : null);
      this.data.set(null);
      if (this.visit()) void this.load(); else this.error.set(`Pick a patient on the ${this.board()} first.`);
    });
  }

  async load(): Promise<void> {
    const seq = ++this.seq;
    this.busy.set(true);
    this.error.set(null);
    try {
      const d = await firstValueFrom(this.api.get<ErJourney>('er/journey', { assessmentNo: this.visit() }));
      if (seq !== this.seq) return;
      this.from.left = d.patient.admitted ? 'after the decision to admit' : 'after arrival';
      this.data.set(d);
    } catch (e) { if (seq === this.seq) this.error.set(toApiError(e).message); } finally { if (seq === this.seq) this.busy.set(false); }
  }

}
