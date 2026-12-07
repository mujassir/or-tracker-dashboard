import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Auth, toApiError } from '../core/auth';

@Component({
  selector: 'v-login',
  imports: [FormsModule],
  template: `
    <form class="card box" (submit)="submit($event)">
      <h1>OR Tracker</h1>
      <p class="muted">Sign in to follow each surgical patient's journey.</p>
      <label>User name <input name="u" [(ngModel)]="userName" autocomplete="username" required /></label>
      <label>Password <input name="p" type="password" [(ngModel)]="password" autocomplete="current-password" required /></label>
      @if (error()) { <p class="notice bad" role="alert">{{ error() }}</p> }
      <button class="btn primary" type="submit" [disabled]="busy()">{{ busy() ? 'Signing in…' : 'Sign in' }}</button>
    </form>
  `,
  styles: `
    :host { display: grid; place-items: center; min-height: 100vh; padding: 24px; box-sizing: border-box; }
    .box { width: min(400px, 100%); display: grid; gap: 14px; padding: 28px; }
    h1 { font-size: 22px; margin: 0; }
    p { margin: 0; }
    label { display: grid; gap: 4px; font-size: 13px; font-weight: 600; color: var(--text-2); }
  `,
})
export class Login {
  private auth = inject(Auth);
  private router = inject(Router);
  private route = inject(ActivatedRoute);
  userName = '';
  password = '';
  busy = signal(false);
  error = signal<string | null>(null);

  async submit(e: Event): Promise<void> {
    e.preventDefault();
    this.busy.set(true); this.error.set(null);
    try {
      await this.auth.login(this.userName.trim(), this.password);
      const next = this.route.snapshot.queryParamMap.get('next');
      await this.router.navigateByUrl(next && next.startsWith('/') && !next.startsWith('//') ? next : '/doctors');
    } catch (err) { this.error.set(toApiError(err).message); this.password = ''; }
    finally { this.busy.set(false); }
  }
}
