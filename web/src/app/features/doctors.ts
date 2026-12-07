import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Api } from '../core/api';
import { toApiError } from '../core/auth';
import { DoctorList, DoctorRow } from '../core/models';
import { Viewing } from '../core/viewing';

type SortKey = 'doctorName' | 'specialty' | 'clinic' | 'admissionRequests' | 'requested' | 'admitted' | 'cancelled' | 'emergency' | 'upcomingOperations';

function iso(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** Sunday of the week that holds the given day (local time). */
function weekStart(d: Date): Date {
  return new Date(d.getFullYear(), d.getMonth(), d.getDate() - d.getDay());
}

/** Issue #2: every doctor with admission requests in the period. Pick one to view the app as that doctor. */
@Component({
  selector: 'v-doctors',
  imports: [FormsModule],
  template: `
    <div class="head">
      <div>
        <h1>Doctors</h1>
        <p class="muted">Doctors with admission requests in the period, from HIS. Pick a doctor to see the OR Tracker as they would.</p>
      </div>
    </div>

    <form class="card filters" (submit)="$event.preventDefault(); load()">
      <label class="field">From <input type="date" name="from" [(ngModel)]="from" required /></label>
      <label class="field">To <input type="date" name="to" [(ngModel)]="to" required /></label>
      <label class="field grow">Search <input type="search" name="q" [ngModel]="query()" (ngModelChange)="query.set($event)" placeholder="Doctor, specialty or clinic" /></label>
      <button class="btn primary" type="submit" [disabled]="busy()">{{ busy() ? 'Loading…' : 'Show' }}</button>
    </form>

    @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }

    @if (data(); as d) {
      <p class="faint">{{ rows().length }} of {{ d.doctors.length }} doctors · {{ d.from }} to {{ d.to }}</p>
      <div class="card table-wrap">
        <table class="data">
          <thead>
            <tr>
              <th><button type="button" (click)="sortBy('doctorName')">Doctor{{ arrow('doctorName') }}</button></th>
              <th><button type="button" (click)="sortBy('specialty')">Specialty{{ arrow('specialty') }}</button></th>
              <th><button type="button" (click)="sortBy('clinic')">Main clinic{{ arrow('clinic') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('admissionRequests')">Admission requests{{ arrow('admissionRequests') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('requested')">Requested{{ arrow('requested') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('admitted')">Admitted{{ arrow('admitted') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('cancelled')">Cancelled{{ arrow('cancelled') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('emergency')">Emergency{{ arrow('emergency') }}</button></th>
              <th class="num"><button type="button" (click)="sortBy('upcomingOperations')">Upcoming operations{{ arrow('upcomingOperations') }}</button></th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (r of rows(); track r.doctorId) {
              <tr [class.selected]="viewing.doctor()?.doctorId === r.doctorId">
                <td><strong>{{ r.doctorName }}</strong></td>
                <td>{{ r.specialty || '—' }}</td>
                <td>{{ r.clinic || '—' }}</td>
                <td class="num"><strong>{{ r.admissionRequests }}</strong></td>
                <td class="num">{{ r.requested }}</td>
                <td class="num">{{ r.admitted }}</td>
                <td class="num">{{ r.cancelled }}</td>
                <td class="num">{{ r.emergency }}</td>
                <td class="num">{{ r.upcomingOperations }}</td>
                <td><button class="btn" type="button" (click)="view(r)">View as doctor</button></td>
              </tr>
            } @empty {
              <tr><td colspan="10" class="muted">No doctor has admission requests in this period.</td></tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
  styles: `
    .head { display: flex; justify-content: space-between; align-items: flex-end; gap: 12px; margin-bottom: 16px; }
    h1 { margin: 0 0 4px; }
    .filters { display: flex; flex-wrap: wrap; gap: 12px; align-items: flex-end; margin-bottom: 16px; }
    .filters .grow { flex: 1; min-width: 200px; }
    tr.selected td { background: var(--accent-soft); }
  `,
})
export class DoctorsPage {
  private api = inject(Api);
  private router = inject(Router);
  viewing = inject(Viewing);

  // Default period: the current week, Sunday to Saturday.
  from = iso(weekStart(new Date()));
  to = iso(new Date(weekStart(new Date()).getTime() + 6 * 86_400_000));
  query = signal('');
  busy = signal(false);
  error = signal<string | null>(null);
  data = signal<DoctorList | null>(null);
  sort = signal<{ key: SortKey; desc: boolean }>({ key: 'admissionRequests', desc: true });

  rows = computed<DoctorRow[]>(() => {
    const list = this.data()?.doctors ?? [];
    const q = this.query().trim().toLowerCase();
    const filtered = q ? list.filter(r => [r.doctorName, r.specialty, r.clinic].some(v => (v ?? '').toLowerCase().includes(q))) : list;
    const { key, desc } = this.sort();
    return [...filtered].sort((a, b) => {
      const x = a[key] ?? '', y = b[key] ?? '';
      const c = typeof x === 'number' && typeof y === 'number' ? x - y : String(x).localeCompare(String(y));
      return desc ? -c : c;
    });
  });

  constructor() { void this.load(); }

  async load(): Promise<void> {
    this.busy.set(true); this.error.set(null);
    try { this.data.set(await firstValueFrom(this.api.get<DoctorList>('doctors', { from: this.from, to: this.to }))); }
    catch (e) { this.error.set(toApiError(e).message); }
    finally { this.busy.set(false); }
  }

  sortBy(key: SortKey): void {
    const s = this.sort();
    this.sort.set({ key, desc: s.key === key ? !s.desc : typeof (this.data()?.doctors[0]?.[key]) === 'number' });
  }

  arrow(key: SortKey): string {
    const s = this.sort();
    return s.key === key ? (s.desc ? ' ↓' : ' ↑') : '';
  }

  view(r: DoctorRow): void {
    this.viewing.set({ doctorId: r.doctorId, name: r.doctorName });
    void this.router.navigate(['/dashboard']);
  }
}
