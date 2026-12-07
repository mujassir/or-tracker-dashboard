import { Component, input, output } from '@angular/core';
import { StageStatus } from '../core/models';
import { fmtDateTime } from './format';

/** One dot of the strip: a step of the OR flow and where it stands. */
export interface StripStage {
  id: string;
  label: string;
  status: StageStatus;
  when: string | null;
  who: string | null;
  detail: string | null;
}

/** Short names under the dots, by step id (the API's OrFlow.Steps). */
const SHORT: Record<string, string> = {
  'request-doctor': 'Req Dr',
  'admission-request': 'Request',
  procedure: 'Proc',
  'booking-request': 'Book',
  approval: 'Apprv',
  admitted: 'Admit',
  'or-scheduled': 'Sched',
  'or-doctor': 'OR Dr',
  'or-confirmed': 'Conf',
  'anaesthesia-eval': 'Anaes',
  'or-labs': 'Labs',
  'or-arrived': 'Arrive',
  'or-started': 'Start',
  'or-ended': 'End',
  'postop-note': 'Note',
};

/**
 * The patient journey graph: the 15 steps of the OR flow as a row of dots (green done, amber waiting, dashed nothing in HIS yet).
 * Shown on each patient of the list and on top of the journey screen. With `interactive` a dot is a button that emits `pick`.
 */
@Component({
  selector: 'v-stage-strip',
  template: `
    <div class="strip" role="list" aria-label="Journey stages" [style.--n]="stages().length">
      @for (s of stages(); track s.id) {
        @if (interactive()) {
          <button type="button" class="mark" role="listitem" [class]="s.status" [class.sel]="selected() === s.id" [title]="tip(s)"
                  [attr.aria-label]="s.label + ': ' + status(s)" (click)="pick.emit(s.id)">
            <span class="dot" aria-hidden="true"></span>
            <span class="lbl">{{ short(s) }}</span>
          </button>
        } @else {
          <div class="mark" role="listitem" [class]="s.status" [title]="tip(s)">
            <span class="dot" aria-hidden="true"></span>
            <span class="lbl">{{ short(s) }}</span>
          </div>
        }
      }
    </div>
  `,
  styles: `
    :host { display: block; }
    /* An even grid with a line behind the dots, so the steps fit a card without scrolling. */
    .strip { display: grid; grid-template-columns: repeat(var(--n, 15), minmax(0, 1fr)); padding: 4px 0; position: relative; }
    .strip::before { content: ''; position: absolute; left: calc(50% / var(--n, 15)); right: calc(50% / var(--n, 15)); top: 10px; height: 2px; background: var(--border); }
    .mark { display: flex; flex-direction: column; align-items: center; gap: 4px; min-width: 0; position: relative; }
    button.mark { all: unset; box-sizing: border-box; display: flex; flex-direction: column; align-items: center; gap: 4px; min-width: 0; position: relative; cursor: pointer; border-radius: 8px; padding: 0 0 2px; }
    button.mark:hover .lbl, button.mark.sel .lbl { color: var(--text); }
    button.mark:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    button.mark.sel .dot { box-shadow: 0 0 0 3px var(--accent-soft); }
    .dot { width: 12px; height: 12px; position: relative; border-radius: 50%; border: 2px solid var(--border-strong); background: var(--surface-2); }
    .mark.done .dot { background: var(--good); border-color: var(--good); }
    .mark.pending .dot { background: var(--warn); border-color: var(--warn); }
    .mark.missing .dot { background: var(--surface-2); border-style: dashed; }
    .lbl { font-size: 9.5px; color: var(--text-3); text-transform: uppercase; text-align: center; line-height: 1.15; overflow-wrap: anywhere; }
    @media (max-width: 640px) {
      .strip { overflow-x: auto; grid-template-columns: repeat(var(--n, 15), 40px); }
      .strip::before { left: 20px; right: 20px; }
      .lbl { font-size: 9px; }
    }
  `,
})
export class StageStrip {
  readonly stages = input.required<StripStage[]>();
  readonly interactive = input(false);
  /** The id of the highlighted dot (interactive only). */
  readonly selected = input<string | null>(null);
  readonly pick = output<string>();

  short = (s: StripStage) => SHORT[s.id] ?? s.label;
  status = (s: StripStage) => (s.status === 'done' ? 'done' : s.status === 'pending' ? 'pending' : 'nothing in HIS yet');
  tip = (s: StripStage) => [s.label, s.status, s.when ? fmtDateTime(s.when) : null, s.who, s.detail].filter(Boolean).join(' · ');
}
