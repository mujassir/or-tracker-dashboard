import { Component, computed, input, output } from '@angular/core';

export interface BarItem { id: string; name: string; value: number | null; text: string; note?: string; }

/** Named amounts as horizontal bars, each a button that picks its item. With values below zero, the bars grow from a middle line. */
@Component({
  selector: 'v-bar-list',
  template: `
    <ul [attr.aria-label]="label()">
      @for (b of bars(); track b.id) {
        <li>
          <button type="button" [class.on]="b.id === selected()" [class.dim]="selected() !== null && b.id !== selected()" [attr.aria-pressed]="b.id === selected()"
                  [title]="b.name + ': ' + b.text + (b.note ? ', ' + b.note : '')" (click)="pick.emit(b.id)">
            <span class="name">{{ b.name }}</span>
            <span class="track" aria-hidden="true">
              @if (signed()) { <i class="zero"></i> }
              @if (b.value) { <i class="fill" [class.neg]="b.value < 0" [class.mid]="signed()" [style.left.%]="b.left" [style.width.%]="b.width"></i> }
            </span>
            <span class="val">{{ b.text }}</span>
            @if (b.note) { <span class="sr-only">{{ b.note }}</span> }
          </button>
        </li>
      } @empty { <li class="faint none">{{ emptyText() }}</li> }
    </ul>
  `,
  styles: `
    ul { list-style: none; margin: 0; padding: 0; max-height: 236px; overflow-y: auto; }
    button { all: unset; box-sizing: border-box; width: 100%; cursor: pointer; display: grid; grid-template-columns: minmax(90px, 36%) minmax(40px, 1fr) minmax(64px, max-content);
             gap: 10px; align-items: center; padding: 5px 8px; border-radius: 6px; }
    button:hover { background: var(--surface-hover); }
    button.on { background: var(--accent-soft); }
    button:focus-visible { outline: 2px solid var(--focus); outline-offset: -2px; }
    .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 13.5px; }
    .track { position: relative; height: 14px; }
    .fill { position: absolute; top: 0; bottom: 0; min-width: 2px; background: var(--chart-1); border-radius: 0 4px 4px 0; }
    .fill.neg { border-radius: 4px 0 0 4px; }
    .zero { position: absolute; left: 50%; top: -5px; bottom: -5px; width: 1px; background: var(--border-strong); }
    .dim .fill { opacity: .4; }
    .val { text-align: right; font-variant-numeric: tabular-nums; font-size: 13.5px; font-weight: 600; white-space: nowrap; }
    .none { padding: 32px 0; text-align: center; }
  `,
})
export class BarList {
  label = input.required<string>();
  items = input.required<BarItem[]>();
  selected = input<string | null>(null);
  emptyText = input('Nothing recorded in HIS for this selection');
  pick = output<string>();

  signed = computed(() => this.items().some(i => (i.value ?? 0) < 0));
  bars = computed(() => {
    const max = Math.max(1e-9, ...this.items().map(i => Math.abs(i.value ?? 0))), half = this.signed();
    return this.items().map(i => {
      const width = (Math.abs(i.value ?? 0) / max) * (half ? 50 : 100);
      return { ...i, width, left: half ? ((i.value ?? 0) < 0 ? 50 - width : 50) : 0 };
    });
  });
}
