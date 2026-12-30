import { Component, computed, ElementRef, input, viewChild } from '@angular/core';

let next = 0;

/** Beside a KPI's value measured on too few cases: an "i" that says why the usual figure is not shown and what helps. On hover, keyboard focus and tap. */
@Component({
  selector: 'v-few-cases',
  host: { '(document:keydown.escape)': 'hide()', '(window:scroll)': 'hide()' },
  template: `
    <button #btn type="button" aria-label="Why few cases?" [attr.aria-describedby]="id" title="" (mouseenter)="show()" (mouseleave)="hide()" (focus)="show()" (blur)="hide()" (click)="show(); $event.stopPropagation()">i</button>
    <span #tip class="tip" popover="manual" role="tooltip" [id]="id">{{ text() }}</span>
  `,
  styles: `
    /* Above the tile's own button, which covers the whole tile. */
    :host { position: relative; z-index: 1; display: inline-block; vertical-align: middle; margin-left: 6px; line-height: 1; letter-spacing: normal; }
    button { all: unset; box-sizing: border-box; position: relative; width: 18px; height: 18px; border-radius: 50%; border: 1.5px solid var(--text-3); color: var(--text-2); font: italic 700 11.5px/15px Georgia, serif; text-align: center; cursor: help; }
    button::after { content: ''; position: absolute; inset: -9px; } /* room for a finger */
    button:hover, button:focus-visible { border-color: var(--accent); color: var(--accent-strong); } button:focus-visible { outline: 2px solid var(--focus); outline-offset: 2px; }
    .tip { position: fixed; inset: auto; margin: 0; box-sizing: border-box; width: max-content; max-width: min(270px, calc(100vw - 16px)); padding: 9px 12px; border: 1px solid var(--border); border-radius: 10px;
           background: var(--surface-solid); color: var(--text); box-shadow: var(--shadow); font-size: 12.5px; font-weight: 450; line-height: 1.45; pointer-events: none; }
  `,
})
export class FewCases {
  cases = input.required<number>();
  min = input.required<number>();
  /** The tile shows the bare count (1 of 3) in place of a percentage, else the words "Few cases" in place of a median or average. */
  percent = input(false);
  readonly id = `few-cases-${next++}`;
  private btn = viewChild.required<ElementRef<HTMLElement>>('btn');
  private tip = viewChild.required<ElementRef<HTMLElement>>('tip');

  text = computed(() => `Only ${this.cases()} ${this.cases() === 1 ? 'case' : 'cases'} to measure in this selection. At least ${this.min()} are needed: with fewer, a single patient can change the ${this.percent() ? 'percentage' : 'figure'} a lot, so ${
    this.percent() ? 'only the count is shown' : 'it is not shown'}. Pick a longer period or remove a filter to see it.`);

  /** Above the "i", or below it when there is no room, and inside the window. */
  show(): void {
    const tip = this.tip().nativeElement, at = this.btn().nativeElement.getBoundingClientRect();
    if (!tip.matches(':popover-open')) tip.showPopover?.();
    const w = tip.offsetWidth, h = tip.offsetHeight, above = at.top - h - 8;
    tip.style.left = `${Math.max(8, Math.min(at.left + at.width / 2 - w / 2, document.documentElement.clientWidth - w - 8))}px`;
    tip.style.top = `${above >= 8 ? above : at.bottom + 8}px`;
  }
  hide(): void { const tip = this.tip().nativeElement; if (tip.matches(':popover-open')) tip.hidePopover?.(); }
}
