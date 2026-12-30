import { Component } from '@angular/core';

/**
 * Data is being read from HIS: a box that stays in the middle of the screen, over whatever the page still shows, wherever it is scrolled to.
 * It goes first in a page whose :host is a block with a min-height, so that there is a middle also before anything has loaded.
 */
@Component({
  selector: 'v-loading-box',
  host: { role: 'status' },
  template: `<span class="card"><span class="v-spin" aria-hidden="true"></span> Loading from HIS…</span>`,
  styles: `
    :host { position: sticky; top: calc(50vh + 28px); z-index: 20; height: 0; display: flex; justify-content: center; pointer-events: none; animation: loading-in .15s .15s both; }
    .card { flex: none; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 12px; width: 180px; height: 116px; margin: -58px 0 0; padding: 0;
            font-size: 13.5px; color: var(--text-2); background: var(--surface-raised); box-shadow: var(--shadow); }
    .v-spin { width: 32px; height: 32px; border-width: 3px; }
    @keyframes loading-in { from { opacity: 0; } }
    @media (prefers-reduced-motion: reduce) { .v-spin { animation-duration: 2.4s; } }
  `,
})
export class LoadingBox {}
