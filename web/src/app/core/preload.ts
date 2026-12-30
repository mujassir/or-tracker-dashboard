import { effect, inject, Injectable, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api } from './api';
import { Auth, hasModule, isDoctor } from './auth';
import { DashboardCache } from './dashboard-cache';
import { MissedStore } from './missed-store';
import { JourneyMilestone, MissedByDoctor, PatientList } from './models';
import { PageCache } from './page-cache';
import { Period } from './period';
import { Viewing } from './viewing';

/**
 * Loads the dashboard (tiles and first page of journeys) and Missed opportunities of the doctor being viewed in the background, once
 * signed in and on every change of doctor or period, and again every few minutes, so opening either page shows its data at once.
 * Only what is not already kept and fresh is asked for. The server logs these requests as prefetched, not as views.
 */
@Injectable({ providedIn: 'root' })
export class Preload {
  /** Wait this long after a change, so the page just opened gets its own data first. */
  private static readonly DELAY_MS = 1500;
  /** Load again this often while the app is open and visible. */
  private static readonly EVERY_MS = 5 * 60_000;

  private api = inject(Api);
  private auth = inject(Auth);
  private viewing = inject(Viewing);
  private period = inject(Period);
  private dashboard = inject(DashboardCache);
  private missed = inject(MissedStore);
  private pages = inject(PageCache);
  private timer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    effect(() => {
      const signedIn = hasModule(this.auth.user(), 'or'); // an ER doctor has none of these pages
      const doctor = this.viewing.doctor();
      this.period.range();
      untracked(() => this.schedule(signedIn && doctor ? Preload.DELAY_MS : null));
    });
    // An admin or director: Missed Summary's opening period (the last week), once after sign-in. The server reads it once for everyone.
    effect(() => {
      const user = this.auth.user();
      if (user && !isDoctor(user)) untracked(() => setTimeout(() => {
        if (this.auth.user() && !this.pages.get('missed-doctors|7', Preload.EVERY_MS)?.fresh)
          void this.pages.fetchOnce('missed-doctors|7', () => firstValueFrom(this.api.get<MissedByDoctor>('missed/doctors', { days: 7, prefetch: 'true' }))).catch(() => { /* the page asks again */ });
      }, Preload.DELAY_MS));
    });
    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') this.schedule(Preload.DELAY_MS); });
  }

  private schedule(ms: number | null): void {
    if (this.timer) clearTimeout(this.timer);
    this.timer = ms === null ? null : setTimeout(() => void this.run(), ms);
  }

  private async run(): Promise<void> {
    this.timer = null;
    const doctor = this.viewing.doctor();
    if (!hasModule(this.auth.user(), 'or') || !doctor) return;
    if (document.visibilityState === 'visible') {
      const range = this.period.range();
      const scope = DashboardCache.scope(doctor.doctorId, range);
      const base = { doctorId: doctor.doctorId, ...range, tab: 'all', openFirst: 'true', prefetch: 'true' };
      const ask = <T>(extra: Record<string, string | number>) => firstValueFrom(this.api.get<T>('patients', { ...base, ...extra }));
      // One after another, the tiles first: their request builds the doctor's list on the server, which the page then reuses.
      try {
        const tiles = DashboardCache.tilesKey(scope);
        if (!this.dashboard.get(tiles)?.fresh)
          await this.dashboard.fetchOnce<JourneyMilestone[]>(tiles, () => ask<PatientList>({ page: 1, pageSize: 0 })
            .then(pl => { if (!pl.milestones) throw new Error('No tiles.'); return pl.milestones; }));
        const list = DashboardCache.listKey(scope, null, null, 1);
        if (!this.dashboard.get(list)?.fresh)
          await this.dashboard.fetchOnce<PatientList>(list, () => ask<PatientList>({ page: 1, pageSize: DashboardCache.PAGE_SIZE }));
        if (!this.missed.cached(doctor.doctorId)?.fresh) await this.missed.fetch(doctor.doctorId, MissedStore.DEFAULT_DAYS, true);
      } catch { /* the page asks again when opened, and shows the error there */ }
    }
    if (this.auth.user() && this.viewing.doctor()) this.schedule(Preload.EVERY_MS);
  }
}
