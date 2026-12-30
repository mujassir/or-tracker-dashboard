import { afterNextRender, Component, computed, ElementRef, HostListener, Injector, inject, input, output, signal, viewChild } from '@angular/core';
import { StageStatus } from '../core/models';
import { fmtDate, fmtDateTime, fmtTime, parseLocal } from './format';

/** One dot of the strip: a step of the OR flow and where it stands. */
export interface StripStage {
  id: string;
  label: string;
  status: StageStatus;
  when: string | null;
  who: string | null;
  detail: string | null;
  /** Shown in red: something that stops the patient going ahead as planned. */
  warning?: string | null;
  /** The ER's steps only: a short name, its own words for the status, and a step this patient does not need. */
  short?: string;
  statusText?: string;
  off?: boolean;
}

/** Short names under the dots, by step id (the API's OrFlow.Steps). */
const SHORT: Record<string, string> = {
  'admission-request': 'Request',
  coordinator: 'Coord',
  'anaesthesia-eval': 'Anaes',
  'admission-booking': 'Admit',
  'or-reception': 'Reception',
  holding: 'Holding',
  or: 'OR',
  'ward-handover': 'Ward',
  postop: 'Post-Op',
};

const STATUS_TEXT: Record<StageStatus, string> = { done: 'Done', pending: 'Waiting', missing: 'Nothing in HIS yet' };

/**
 * The patient journey graph: the 8 steps of the OR flow (the SME's, with admission and booking as one, theatre and recovery as one) as a row of dots (green done, amber waiting, red held up, dashed nothing in HIS yet).
 * Shown on each patient of the list and on top of the journey screen. Hovering a step bolds its name, rings its dot and shows
 * the step's full name in a tooltip. With `interactive` a dot is a button that emits `pick`.
 */
@Component({
  selector: 'v-stage-strip',
  template: `
    <div class="strip" role="list" aria-label="Journey stages" [style.--n]="stages().length">
      @for (s of stages(); track s.id) {
        @if (interactive()) {
          <button type="button" class="mark" role="listitem" [class]="s.status" [class.alert]="isHeld(s)" [class.sel]="selected() === s.id"
                  [attr.aria-label]="s.label + ': ' + statusText(s)" (click)="pick.emit(s.id)"
                  (mouseenter)="show($event, s)" (focus)="show($event, s)" (mouseleave)="hide()" (blur)="hide()">
            <span class="dot" aria-hidden="true"></span>
            <span class="lbl">{{ short(s) }}</span>
            @if (times()) { <span class="when">@if (whenText()[$index]; as w) { @if (w.day) { {{ w.day }}<br /> }{{ w.time }} } @else { — }</span> }
          </button>
        } @else {
          <div class="mark" role="listitem" [class]="s.status" [class.alert]="isHeld(s)" [class.off]="s.off" [attr.aria-label]="s.label + ': ' + statusText(s)"
               (mouseenter)="show($event, s)" (mouseleave)="hide()">
            <span class="dot" aria-hidden="true"></span>
            <span class="lbl">{{ short(s) }}</span>
            @if (times()) { <span class="when">@if (whenText()[$index]; as w) { @if (w.day) { {{ w.day }}<br /> }{{ w.time }} } @else { — }</span> }
          </div>
        }
      }
    </div>
    <!-- In the top layer, so no card or scroll area can clip it. The content is also in each step's aria-label. -->
    <div #tipEl class="tip" popover="manual" role="tooltip" aria-hidden="true">
      @if (tipStage(); as t) {
        <strong>{{ t.label }}</strong>
        <span class="st" [class]="t.status">{{ statusText(t) }}</span>
        @if (t.warning) { <span class="alert-text">{{ t.warning }}</span> }
        @if (more(t); as m) { <span class="more">{{ m }}</span> }
      }
    </div>
  `,
  styles: `
    :host { display: block; }
    /* An even grid with a line behind the dots, so the steps fit a card without scrolling. */
    .strip { display: grid; grid-template-columns: repeat(var(--n, 11), minmax(0, 1fr)); padding: 7px 0 4px; position: relative; }
    .strip::before { content: ''; position: absolute; left: calc(50% / var(--n, 11)); right: calc(50% / var(--n, 11)); top: 13px; height: 2px; background: var(--border); }
    .mark { display: flex; flex-direction: column; align-items: center; gap: 5px; min-width: 0; position: relative; cursor: default; }
    button.mark { all: unset; box-sizing: border-box; display: flex; flex-direction: column; align-items: center; gap: 5px; min-width: 0; position: relative; cursor: pointer; border-radius: 8px; padding: 0 0 2px; }
    button.mark:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .dot { --ring: var(--border-strong); width: 12px; height: 12px; position: relative; border-radius: 50%; border: 2px solid var(--border-strong); background: var(--surface-2);
           transition: box-shadow .12s; }
    .mark.done .dot { background: var(--good); border-color: var(--good); --ring: var(--good); }
    .mark.pending .dot { background: var(--warn); border-color: var(--warn); --ring: var(--warn); }
    .mark.missing .dot { background: var(--surface-2); border-style: dashed; }
    .mark.off .dot { background: var(--surface-3); border-color: transparent; }
    .mark.alert .dot { background: var(--bad); border-color: var(--bad); --ring: var(--bad); }
    /* With times: the step's date and time under its name (the journey screen). */
    .when { font-size: 10.5px; color: var(--text-2); text-align: center; line-height: 1.2; font-variant-numeric: tabular-nums; white-space: nowrap; }
    .mark.missing .when { color: var(--text-3); }
    .lbl { font-size: 9.5px; color: var(--text-3); text-transform: uppercase; text-align: center; line-height: 1.15; overflow-wrap: anywhere; }
    /* Hover, focus and the open step: the name in bold, the dot in a gap and an outer ring that shows against any background. */
    .mark:hover .lbl, .mark:focus-visible .lbl, .mark.sel .lbl { color: var(--text); font-weight: 700; }
    .mark:hover .dot, .mark:focus-visible .dot, .mark.sel .dot { box-shadow: 0 0 0 3px var(--surface-solid), 0 0 0 5px var(--ring); }

    .tip { position: fixed; inset: auto; left: 0; top: 0; margin: 0; width: max-content; max-width: min(280px, calc(100vw - 16px)); overflow: visible; visibility: hidden;
           padding: 8px 11px; border: 1px solid var(--border-strong); border-radius: var(--radius-sm); background: var(--surface-solid); color: var(--text);
           box-shadow: var(--shadow-lg); font-size: 12.5px; line-height: 1.35; pointer-events: none; }
    .tip:popover-open { display: grid; gap: 2px; }
    .tip strong { font-size: 13px; }
    .tip .st { font-weight: 600; }
    .tip .st.done { color: var(--good); }
    .tip .st.pending { color: var(--warn); }
    .tip .st.missing { color: var(--text-3); }
    .tip .more { color: var(--text-2); }
    .tip .alert-text { color: var(--bad); font-weight: 600; }
    .tip::after { content: ''; position: absolute; left: var(--ax, 50%); bottom: -6px; width: 9px; height: 9px; margin-left: -5px; transform: rotate(45deg);
                  background: var(--surface-solid); border-right: 1px solid var(--border-strong); border-bottom: 1px solid var(--border-strong); }
    .tip.below::after { bottom: auto; top: -6px; border: 0; border-left: 1px solid var(--border-strong); border-top: 1px solid var(--border-strong); }
    @media (max-width: 640px) {
      .strip { overflow-x: auto; grid-template-columns: repeat(var(--n, 11), 40px); }
      .strip::before { left: 20px; right: 20px; }
      .lbl { font-size: 9px; }
      .strip:has(.when) { grid-template-columns: repeat(var(--n, 11), 52px); }
      .when { font-size: 9.5px; }
    }
  `,
})
export class StageStrip {
  readonly stages = input.required<StripStage[]>();
  readonly interactive = input(false);
  /** Show each step's date and time under its name. */
  readonly times = input(false);
  /** The id of the highlighted dot (interactive only). */
  readonly selected = input<string | null>(null);
  readonly pick = output<string>();

  private injector = inject(Injector);
  private tipEl = viewChild.required<ElementRef<HTMLElement>>('tipEl');
  tipStage = signal<StripStage | null>(null);

  short = (s: StripStage) => s.short ?? SHORT[s.id] ?? s.label;
  /**
   * With times: what shows under each step. The first step with a time shows its date and time; the next ones the time alone while
   * the date stays the same, and the date again (with the time) on the step where it changes. A date alone (HIS gave no time) shows the date.
   */
  readonly whenText = computed<({ day: string | null; time: string } | null)[]>(() => {
    let lastDay: string | null = null;
    return this.stages().map(s => {
      if (!s.when) return null;
      const d = this.day(s.when), c = this.clock(s.when);
      const showDay = d !== lastDay || !c;
      lastDay = d;
      return c ? { day: showDay ? d : null, time: c } : { day: null, time: d };
    });
  });

  /** "8 Dec", with the year when it is not this year. */
  day = (iso: string) => {
    const y = parseLocal(iso)?.getFullYear();
    return fmtDate(iso) + (y && y !== new Date().getFullYear() ? ` ${y}` : '');
  };
  /** "15:15", or nothing when HIS gave the date alone (00:00). */
  clock = (iso: string) => { const t = fmtTime(iso); return t === '00:00' || t === '—' ? null : t; };
  /**
   * Red: a warning on a step that is not done (unfit, claim rejected): the patient is held up there. A done step stays green with its
   * warning (a checklist item answered No, times out of order), which the tooltip and the step itself still show.
   */
  isHeld = (s: StripStage) => !!s.warning && s.status !== 'done';
  statusText = (s: StripStage) => (s.statusText ?? STATUS_TEXT[s.status]) + (s.warning ? `: ${s.warning}` : '');
  /** When, who and what, as one line under the status. */
  more = (s: StripStage) => [s.when ? fmtDateTime(s.when) : null, s.who, s.detail].filter(Boolean).join(' · ');

  /** Shows the tooltip above the dot (below it when there is no room), kept inside the window. */
  show(ev: Event, s: StripStage): void {
    const dot = (ev.currentTarget as HTMLElement).querySelector('.dot');
    const tip = this.tipEl().nativeElement;
    if (!dot) return;
    this.tipStage.set(s);
    tip.style.visibility = 'hidden';
    if (!tip.matches(':popover-open')) tip.showPopover?.();
    // The text is drawn on the next render; measure after it.
    afterNextRender(() => {
      const r = dot.getBoundingClientRect();
      const w = tip.offsetWidth, h = tip.offsetHeight;
      const cx = r.left + r.width / 2;
      const left = Math.min(Math.max(cx - w / 2, 8), Math.max(8, window.innerWidth - w - 8));
      const above = r.top - h - 14 >= 8;
      tip.classList.toggle('below', !above);
      tip.style.left = `${left}px`;
      tip.style.top = `${above ? r.top - h - 14 : r.bottom + 14}px`;
      tip.style.setProperty('--ax', `${cx - left}px`);
      tip.style.visibility = 'visible';
    }, { injector: this.injector });
  }

  @HostListener('window:scroll')
  @HostListener('window:resize')
  hide(): void {
    const tip = this.tipEl().nativeElement;
    tip.style.visibility = 'hidden';
    if (tip.matches(':popover-open')) tip.hidePopover?.();
  }
}
