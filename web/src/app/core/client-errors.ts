import { HttpErrorResponse } from '@angular/common/http';
import { ErrorHandler, inject, Injectable, Injector } from '@angular/core';
import { Api } from './api';
import { Auth } from './auth';

/** Errors in the browser go to the server's log too: a page that breaks leaves no other trace there. */
@Injectable()
export class ClientErrors extends ErrorHandler {
  /** Per page load; the same error is sent once. */
  private static readonly MAX = 10;
  private injector = inject(Injector);
  private sent = new Set<string>();

  override handleError(error: unknown): void {
    super.handleError(error);
    try {
      const e = (error as { rejection?: unknown } | null)?.rejection ?? error;
      if (e instanceof HttpErrorResponse) return; // the server has logged its own
      const message = e instanceof Error ? `${e.name}: ${e.message}` : String(e), key = `${location.pathname}|${message}`;
      if (this.sent.has(key) || this.sent.size >= ClientErrors.MAX || !this.injector.get(Auth).user()) return;
      this.sent.add(key);
      this.injector.get(Api).post('client-errors', { message: message.slice(0, 1000), stack: e instanceof Error ? e.stack?.slice(0, 4000) : null, page: location.pathname + location.search })
        .subscribe({ error: () => { /* reporting an error must not make another */ } });
    } catch { /* as above */ }
  }
}
