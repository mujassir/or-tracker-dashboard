import { Component, computed, input, output, signal } from '@angular/core';
import { JourneyStep } from '../core/models';
import { fmtDate, fmtTime, parseLocal } from './format';

/** 25 → "25m", 125 → "2h 5m", 1560 → "1d 2h". */
function span(minutes: number): string {
  const v = Math.round(Math.max(0, minutes));
  const d = Math.floor(v / 1440), h = Math.floor((v % 1440) / 60), m = v % 60;
  return d > 0 ? `${d}d${h ? ` ${h}h` : ''}` : h > 0 ? `${h}h${m ? ` ${m}m` : ''}` : `${m}m`;
}

/**
 * A journey step's own timeline: its events (JourneyStep.events) as a vertical line of dots, earliest first, with the day where it changes,
 * the time, and the time since the event before (none on a planned time). Planned times have a hollow dot, noted events an amber one.
 * An event whose section the step shows is a button: hovering or focusing it emits `hover` (the section's title, then null), clicking it `pick`.
 */
@Component({
  selector: 'v-step-timeline',
  template: `
    <h3>Timeline</h3>
    <ol>
      @for (e of events(); track $index) {
        <li [class.planned]="e.planned" [class.noted]="!!e.note" [class.on]="picked() === $index">
          <button type="button" class="row" [disabled]="!e.linked" [attr.aria-label]="e.label + (e.linked ? ', show ' + e.section : '')"
                  (mouseenter)="hover.emit(e.linked ? e.section : null)" (focus)="hover.emit(e.linked ? e.section : null)"
                  (mouseleave)="hover.emit(null)" (blur)="hover.emit(null)" (click)="go($index, e.section)">
            <span class="t">
              @if (e.day) { <span class="day">{{ e.day }}</span> }
              @if (e.time) { <span class="clock">{{ e.time }}</span> }
              @if (e.gap) { <span class="gap">{{ e.gap }}</span> }
            </span>
            <span class="mark" aria-hidden="true"></span>
            <span class="ev">
              <span class="lbl">{{ e.label }}@if (e.planned) { <span class="tag">planned</span> }</span>
              @if (e.who) { <span class="who">{{ e.who }}</span> }
              @if (e.note) { <span class="note">{{ e.note }}</span> }
            </span>
          </button>
        </li>
      }
    </ol>
  `,
  styles: `
    :host { display: block; margin-top: 12px; padding: 4px 14px 12px; border: 1px solid var(--border); border-radius: var(--radius-sm); background: var(--surface-solid); }
    h3 { margin: 8px 0 10px; }
    ol { list-style: none; margin: 0; padding: 0; }
    li { position: relative; padding-bottom: 8px; }
    li:last-child { padding-bottom: 0; }
    /* The line between the dots, from this dot down to the next. */
    li:not(:last-child)::after { content: ''; position: absolute; left: 84px; top: 10px; bottom: -6px; width: 2px; background: var(--border); }
    .row { all: unset; box-sizing: border-box; display: grid; grid-template-columns: 70px 14px minmax(0, 1fr); column-gap: 8px; width: calc(100% + 12px);
           margin: -4px -6px 0; padding: 4px 6px; cursor: pointer; }
    .row:disabled { cursor: default; }
    /* Hover, focus and the event last clicked: only the circle changes (a ring around it), not the text beside it. */
    .row:focus-visible { outline: none; }
    .t { display: flex; flex-direction: column; align-items: flex-end; text-align: right; font-size: 12px; line-height: 1.3; font-variant-numeric: tabular-nums; }
    .day { font-weight: 700; color: var(--text); white-space: nowrap; }
    .clock { color: var(--text-2); }
    .gap { font-size: 11px; color: var(--text-3); }
    .mark { --ring: var(--accent); position: relative; z-index: 1; width: 10px; height: 10px; margin: 3px 0 0 1px; border-radius: 50%;
            background: var(--accent); border: 2px solid var(--accent); transition: box-shadow .12s; }
    li.planned .mark { background: var(--surface-solid); border-style: dashed; border-color: var(--text-3); --ring: var(--text-3); }
    li.noted .mark { background: var(--warn); border-color: var(--warn); --ring: var(--warn); }
    .row:not(:disabled):hover .mark, li.on .mark { box-shadow: 0 0 0 3px var(--surface-solid), 0 0 0 5px var(--ring); }
    .row:focus-visible .mark { box-shadow: 0 0 0 3px var(--surface-solid), 0 0 0 5px var(--focus); }
    .ev { display: flex; flex-direction: column; gap: 1px; min-width: 0; font-size: 13px; line-height: 1.35; }
    .lbl { font-weight: 600; overflow-wrap: anywhere; }
    li.planned .lbl { font-weight: 500; color: var(--text-2); }
    .tag { margin-left: 6px; padding: 0 6px; border-radius: 999px; font-size: 10.5px; font-weight: 600; border: 1px dashed var(--border-strong); color: var(--text-3); vertical-align: 1px; }
    .who { font-size: 12px; color: var(--text-2); }
    .note { align-self: flex-start; margin-top: 2px; padding: 1px 7px; border-radius: 6px; font-size: 11.5px; font-weight: 600; background: var(--warn-soft); color: var(--warn); }
  `,
})
export class StepTimeline {
  readonly step = input.required<JourneyStep>();
  /** The title of the section of the hovered or focused event; null when it leaves. */
  readonly hover = output<string | null>();
  /** The title of the section of the clicked event. */
  readonly pick = output<string>();

  /** The event last clicked, ringed until another is. */
  readonly picked = signal<number | null>(null);

  readonly events = computed(() => {
    const s = this.step();
    let lastDay: string | null = null, lastAt: Date | null = null;
    return (s.events ?? []).map(e => {
      const at = parseLocal(e.at);
      const day = fmtDate(e.at, true), t = fmtTime(e.at);
      const showDay = day !== lastDay;
      lastDay = day;
      let gap: string | null = null;
      if (!e.planned && at) {
        if (lastAt) gap = '+' + span((at.getTime() - lastAt.getTime()) / 60000);
        lastAt = at;
      }
      const linked = !!e.section && s.sections.some(x => x.title === e.section);
      return { ...e, day: showDay ? day : null, time: t === '00:00' ? null : t, gap, linked };
    });
  });

  go(i: number, section: string | null): void {
    if (!section) return;
    this.picked.set(i);
    this.pick.emit(section);
  }
}
