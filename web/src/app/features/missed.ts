import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { MissedCase, MissedOpportunities } from '../core/models';
import { Viewing } from '../core/viewing';
import { fmtDate, fmtTime } from '../shared/format';

type ContactFilter = 'all' | 'none' | 'no-response' | 'responded';

/**
 * Missed opportunities: the doctor's surgery requests that never led to surgery, grouped by where each stopped (no OT booking, no
 * approval request, the insurer, never booked in the OR, cancelled...), with the OR coordinator's contacts with the patient.
 */
@Component({
  selector: 'v-missed',
  imports: [RouterLink],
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
                      [title]="l.title" (click)="setDays(l.days)">{{ l.label }}</button>
            }
          </div>
        </div>
      }
    </div>

    @if (!viewing.doctor()) {
      <div class="card"><p class="notice warn">Pick a doctor on the <a routerLink="/doctors">Doctors</a> page first.</p></div>
    } @else {
      @if (error()) { <p class="notice bad" role="alert">{{ error() }} <button type="button" class="btn sm" (click)="load()">Try again</button></p> }

      @if (data(); as d) {
        <!-- Where the requests stopped, in the order of the pathway. A stage filters the list; one with nobody in it cannot be picked. -->
        <div class="stages" role="group" aria-label="Where the requests stopped" [class.stale]="busy()">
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
          (at least {{ d.settings.staleDays }} days ago) @if (busy()) { · <span role="status">Loading…</span> }
        </p>

        <div class="table-wrap">
          <table class="data mlist">
            <thead><tr><th>Patient</th><th>Requested</th><th>Stopped at</th><th>Contact with the patient</th><th><span class="sr-only">Actions</span></th></tr></thead>
            <tbody>
              @for (c of rows(); track c.admissionRequestNo) {
                <tr>
                  <td class="pt">
                    <strong class="name">{{ c.patientName || 'Patient ' + c.patientId }}</strong>
                    <div class="faint small nowrap">MRN {{ c.mrn }}@if (c.ageYears !== null || c.sex) { · {{ c.ageYears ?? '—' }}{{ c.sex ? ', ' + c.sex : '' }} }</div>
                    @if (c.mobile) { <div class="small nowrap">{{ c.mobile }}</div> }
                    @if (c.emergency) { <span class="chip bad">Emergency</span> }
                  </td>
                  <td>
                    <div class="nowrap">{{ date(c.requestDate) }} <span class="faint">· {{ c.daysSince }} days ago</span></div>
                    <div class="faint small">Request {{ c.admissionRequestNo }}@if (c.requestingDoctor) { · {{ c.requestingDoctor }} }</div>
                    @if (c.procedures || c.diagnosis) { <div class="small">{{ c.procedures || c.diagnosis }}</div> }
                  </td>
                  <td class="stop">
                    <strong>{{ stageLabel(c.stage) }}</strong>
                    <div class="small">{{ c.detail }}</div>
                    <div class="faint small">{{ c.payer === 'cash' ? 'Cash' : (c.insurer || 'Insured') }}@if (c.approval) { · {{ c.approval }} }</div>
                  </td>
                  <td class="ct">
                    @switch (c.contact.status) {
                      @case ('none') { <span class="chip bad">Not contacted</span> }
                      @case ('no-response') { <span class="chip warn">No response · {{ c.contact.count }} {{ c.contact.count === 1 ? 'try' : 'tries' }}</span> }
                      @default { <span class="chip info">Responded</span> }
                    }
                    @if (c.contact.feedback) { <div class="feedback">“{{ c.contact.feedback }}”</div> }
                    @if (c.contact.last) {
                      <div class="faint small">Last: {{ date(c.contact.last) }}, {{ c.contact.lastType }}@if (c.contact.lastBy) { · {{ c.contact.lastBy }} }</div>
                    }
                  </td>
                  <td class="acts">
                    @if (c.contacts.length) {
                      <button type="button" class="btn sm" [attr.aria-expanded]="open() === c.admissionRequestNo"
                              (click)="open.set(open() === c.admissionRequestNo ? null : c.admissionRequestNo)">
                        {{ open() === c.admissionRequestNo ? 'Hide' : 'Contacts' }} ({{ c.contacts.length }})
                      </button>
                    }
                    @if (c.reservationId) {
                      <a class="btn sm" routerLink="/journey" [queryParams]="{ reservation: c.reservationId, patient: c.patientId, admission: c.admissionNo }">Journey</a>
                    }
                  </td>
                </tr>
                @if (open() === c.admissionRequestNo) {
                  <tr class="history"><td colspan="5">
                    <ol class="hist" [attr.aria-label]="'Contacts with ' + (c.patientName || 'the patient')">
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
                  </td></tr>
                }
              } @empty {
                <tr><td colspan="5"><p class="empty">
                  @if (d.cases.length === 0) { No missed opportunities: every surgery requested in this period went ahead or is booked. }
                  @else { No request matches these filters. }
                </p></td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (busy()) {
        <p class="muted" role="status">Loading from HIS…</p>
      }
    }
  `,
  styles: `
    h1 { margin: 0 0 4px; }
    .head { display: flex; flex-wrap: wrap; gap: 12px; justify-content: space-between; align-items: flex-end; margin-bottom: 14px; }
    .look { display: flex; flex-direction: column; gap: 4px; }
    .look-lbl { font-size: 12.5px; color: var(--text-3); }
    .look .tabs { margin: 0; }
    .stale { opacity: .6; }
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
    .mlist td { vertical-align: top; }
    .mlist .name { display: block; }
    .mlist .chip { margin-top: 4px; }
    .pt { min-width: 160px; }
    .stop { min-width: 200px; }
    .ct { min-width: 190px; }
    .feedback { font-style: italic; margin-top: 4px; }
    .acts { white-space: nowrap; text-align: right; }
    .acts .btn + .btn { margin-left: 6px; }
    .btn.sm { padding: 4px 10px; font-size: 12.5px; }
    tr.history td { background: var(--surface-2); }
    .hist { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 6px; }
    .hist li { display: flex; flex-wrap: wrap; gap: 4px 12px; align-items: baseline; padding: 6px 10px; border-left: 3px solid var(--warn);
               background: var(--surface-solid); border-radius: 4px; }
    .hist li.ok { border-left-color: var(--good); }
    .hist .when { font-variant-numeric: tabular-nums; color: var(--text-2); font-size: 12.5px; }
    .sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }
    .empty { margin: 0; padding: 12px 14px; border-radius: var(--radius-sm); background: var(--surface-2); color: var(--text-2); }
  `,
})
export class MissedPage {
  private api = inject(Api);
  viewing = inject(Viewing);

  /** Look back (days of requests). */
  readonly lookbacks = [
    { days: 30, label: '1M', title: 'Requested in the last month' },
    { days: 90, label: '3M', title: 'Requested in the last 3 months' },
    { days: 180, label: '6M', title: 'Requested in the last 6 months' },
    { days: 365, label: '1Y', title: 'Requested in the last year' },
  ];
  days = signal(180);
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

  stageLabel = (id: string) => this.data()?.stages.find(s => s.id === id)?.label ?? id;
  /** "Mon 23 Nov", with the year when it is not this year ("Sun 14 Dec 2025"). */
  date = (v: string | null) => {
    const y = v ? Number(v.slice(0, 4)) : NaN;
    return fmtDate(v, true) + (y && y !== new Date().getFullYear() ? ` ${y}` : '');
  };
  time = fmtTime;
}
