import { effect, inject, Injectable } from '@angular/core';
import { Auth } from './auth';

interface Entry { data: unknown; at: number; }

/**
 * Answers of the pages that show every doctor (Doctors, Missed Summary), and what each page showed (search, sort, page, period tab),
 * kept in memory while the app is open, so going back to a page shows it at once, as it was left, while fresh data loads quietly.
 * Not tied to the doctor viewed. Cleared on sign-out: it holds patient counts.
 */
@Injectable({ providedIn: 'root' })
export class PageCache {
  /** At most this many answers are kept; the oldest go first. */
  private static readonly MAX = 40;

  private readonly entries = new Map<string, Entry>();
  private readonly pending = new Map<string, Promise<unknown>>();
  private readonly views = new Map<string, unknown>();

  constructor() {
    const auth = inject(Auth);
    effect(() => { if (!auth.user()) { this.entries.clear(); this.pending.clear(); this.views.clear(); } });
  }

  /** The answer kept for the key, and whether it is younger than freshMs (then not asked for again). */
  get<T>(key: string, freshMs: number): { data: T; fresh: boolean } | null {
    const e = this.entries.get(key);
    return e ? { data: e.data as T, fresh: Date.now() - e.at < freshMs } : null;
  }

  /** Asks for an answer, or joins the same request already on its way, and keeps the answer. */
  fetchOnce<T>(key: string, fetch: () => Promise<T>): Promise<T> {
    const on = this.pending.get(key);
    if (on) return on as Promise<T>;
    const p = fetch()
      .then(d => {
        this.entries.delete(key); // re-insert: the map's order is the age order
        this.entries.set(key, { data: d, at: Date.now() });
        while (this.entries.size > PageCache.MAX) this.entries.delete(this.entries.keys().next().value!);
        return d;
      })
      .finally(() => this.pending.delete(key));
    this.pending.set(key, p);
    return p;
  }

  /** What a page showed when left. */
  view<T>(page: string): T | null { return (this.views.get(page) as T | undefined) ?? null; }
  keepView(page: string, view: unknown): void { this.views.set(page, view); }
}
