import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { Auth, erBoardName, isDoctor, toApiError } from '../core/auth';
import { ErJourney, ErPatient, ErStep } from '../core/er-models';
import { Icon } from '../shared/icon';
import { LoadingBox } from '../shared/loading-box';
import { fmtDate, fmtDateTime, fmtMinutes, fmtTime } from '../shared/format';
import { injectOpenOrJourney } from '../shared/or-journey';

const OUTCOME: Record<ErPatient['outcome'], string> = {
  'in-er': 'In the ER', ward: 'Arrived on ward', or: 'Moved to OR', admitted: 'Admitted', discharged: 'Left the ER', unseen: 'Left without being seen',
};
const STATUS: Record<ErStep['status'], string> = { done: 'Done', now: 'Waiting', pending: 'To come', missing: 'Not recorded in HIS', none: 'Not needed' };

/** One patient's way through the ER (/er-journey?visit=): each step with its time and how long it took, to the ward or the OR, where the OR journey takes over. */
@Component({
  selector: 'v-er-journey',
  imports: [RouterLink, LoadingBox, Icon],
  template: `
    @if (busy()) { <v-loading-box /> }
    <p class="back"><a routerLink="/er-board">← {{ board() }}</a></p>
    @if (error()) { <p class="notice bad" role="alert">{{ error() }} @if (visit()) { <button type="button" class="btn" (click)="load()">Try again</button> }</p> }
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
        <div class="stairs"><ol>
          @for (s of p.steps; track s.id) {
            <li [class]="s.status" [class.red]="s.tone === 'red'" [class.dated]="days()[$index]" [style.--i]="$index">
              @if (days()[$index]; as day) { <span class="day">{{ day }}</span> }
              <span class="at" [class.none-yet]="!s.at">{{ s.at ? time(s.at) : status[s.status] }}</span>
              @if (s.minutes !== null) {
                <span class="took" [class.bad]="s.tone === 'red'" [class.warn]="s.tone === 'amber'">{{ mins(s.minutes) }} {{ from[s.id] }}{{ s.targetMinutes !== null ? ', target ' + mins(s.targetMinutes) : '' }}</span>
              }
              <span class="dot" aria-hidden="true"></span>
              <div class="body">
                <h3>@if (s.id === 'left') { @if (went(); as w) { <span class="went" [class.coming]="w.coming" [title]="w.title"><v-icon [name]="w.icon" [size]="18" /></span> } }{{ s.label }}</h3>
                @if (s.detail) { <p>{{ s.detail }}</p> }
                @if (s.who) { <p class="muted">{{ s.who }}</p> }
                @if (s.id === 'left' && p.orJourney) { <button type="button" class="btn" (click)="openOr(p)">OR journey</button> }
              </div>
            </li>
          }
        </ol></div>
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
    :host { display: block; min-height: 75vh; }
    .small { font-size: 12.5px; } .back { margin-bottom: 10px; }
    .head { display: flex; flex-wrap: wrap; gap: 8px 16px; justify-content: space-between; align-items: flex-start; margin-bottom: 10px; }
    .state { display: flex; flex-direction: column; text-align: right; } .state strong { font-size: 16px; }
    /* The journey as a line stepping down to the right (--step a time), the arrival at the top left. Left of each dot (--w) the date, the time and how long the step took; right of it the step. */
    .stairs { container-type: inline-size; }
    ol { --w: 170px; --gap: 14px; --dot: 18px; --step: clamp(24px, 6cqw, 76px); list-style: none; margin: 0; padding: 18px 0 0; }
    li { position: relative; margin-left: calc(var(--i) * var(--step)); display: grid; grid-template-columns: var(--w) var(--dot) minmax(0, 1fr); grid-template-rows: 22px 1fr; gap: 0 var(--gap); min-height: 64px; box-sizing: border-box; padding-bottom: 18px; }
    li:has(+ .dated) { padding-bottom: 34px; } li:last-child { min-height: 0; padding-bottom: 0; }
    /* From a dot along its stair and down to the next dot. */
    li:not(:last-child)::before { content: ''; position: absolute; left: calc(var(--w) + var(--gap) + var(--dot) / 2 - 1px); top: 10px; width: calc(var(--step) + 2px); height: 100%; box-sizing: border-box; border: solid var(--border-strong); border-width: 2px 2px 0 0; }
    li.done:not(:last-child)::before { border-color: var(--good); }
    .dot { grid-area: 1 / 2; position: relative; z-index: 1; width: var(--dot); height: var(--dot); margin-top: calc(11px - var(--dot) / 2); box-sizing: border-box; border-radius: 50%; border: 2px solid var(--border-strong); background: var(--surface-solid); }
    .done > .dot { background: var(--good); border-color: var(--good); box-shadow: inset 0 0 0 3px var(--surface-solid); } .now > .dot { border-width: 3px; border-color: var(--warn); } .now.red > .dot { border-color: var(--bad); }
    .missing > .dot { border-style: dashed; border-color: var(--text-3); } .none > .dot { background: var(--border-strong); }
    .day { position: absolute; top: -17px; left: 0; width: var(--w); text-align: right; font-size: 12.5px; font-weight: 600; color: var(--text-2); white-space: nowrap; }
    .at { grid-area: 1 / 1; text-align: right; font-size: 14px; font-weight: 650; line-height: 22px; font-variant-numeric: tabular-nums; }
    .took { grid-area: 2 / 1; text-align: right; font-size: 12.5px; line-height: 1.4; color: var(--text-2); font-variant-numeric: tabular-nums; } .took.bad { color: var(--bad); } .took.warn { color: var(--warn); }
    .body { grid-area: 1 / 3 / 3 / 4; } li:not(:last-child) > .body { margin-left: calc(var(--step) - var(--dot) / 2); } .body h3 { line-height: 22px; }
    /* A phone: small steps, and how long it took goes under the step. */
    @media (max-width: 640px) {
      ol { --w: 60px; --gap: 9px; --dot: 14px; --step: 9px; } li { grid-template-rows: auto auto; } .body { grid-area: 1 / 3; } .took { grid-area: 2 / 3; text-align: left; } li:not(:last-child) > .took { margin-left: calc(var(--step) - var(--dot) / 2); }
      .day { width: auto; } .state { text-align: left; }
    }
    .at.none-yet { font-size: 13px; font-weight: 500; color: var(--text-3); } .now > .at.none-yet { font-weight: 650; color: var(--text); }
    h3 { font-size: 15px; margin: 0; } .body p { margin: 1px 0 0; font-size: 13.5px; } .body .btn { margin-top: 8px; }
    .went { display: inline-block; vertical-align: -3px; margin-right: 6px; color: var(--accent); } .went.coming { color: var(--text-3); }
    .pending h3, .none h3 { color: var(--text-3); }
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

  /** The picture beside the last step: where the patient went. Home only when HIS's disposition says so: a transfer, or a patient who left unseen, gets the door. Grey while still in the ER: where they are to go, the door until that is decided. */
  went = computed(() => {
    const p = this.data()?.patient;
    if (!p) return null;
    if (p.outcome === 'in-er') {
      if (!p.admitted) return { icon: 'logout', title: 'Still in the ER, no decision yet', coming: true };
      return p.steps.some(s => s.id === 'left' && s.label === 'OR ADT') ? { icon: 'hospital', title: 'Still in the ER, to go to the OR', coming: true } : { icon: 'bed', title: 'Still in the ER, to go to a ward', coming: true };
    }
    if (p.outcome === 'or') return { icon: 'hospital', title: 'Moved to the OR', coming: false };
    if (p.outcome === 'ward') return { icon: 'bed', title: 'Arrived on the ward', coming: false };
    const to = p.outcome === 'discharged' ? p.steps.find(s => s.id === 'decision')?.detail ?? '' : '';
    return /\bhome\b/i.test(to) && !/nursing home/i.test(to) ? { icon: 'home', title: to, coming: false } : { icon: 'logout', title: to || OUTCOME[p.outcome], coming: false };
  });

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
