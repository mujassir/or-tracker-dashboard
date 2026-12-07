import { HttpClient, HttpEvent, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** The API is served by the same app, under /api (ng serve proxies it to the .NET app). */
export const API = '/api';

export type Params = Record<string, string | number | boolean | null | undefined>;

@Injectable({ providedIn: 'root' })
export class Api {
  private http = inject(HttpClient);

  private params(p?: Params): HttpParams {
    let hp = new HttpParams();
    for (const [k, v] of Object.entries(p ?? {})) if (v !== null && v !== undefined && v !== '') hp = hp.set(k, String(v));
    return hp;
  }

  get<T>(path: string, params?: Params): Observable<T> { return this.http.get<T>(`${API}/${path}`, { params: this.params(params) }); }
  post<T>(path: string, body: unknown): Observable<T> { return this.http.post<T>(`${API}/${path}`, body); }
  /** A POST that reports upload progress: HttpEventType.UploadProgress events, then the Response. */
  upload<T>(path: string, body: FormData): Observable<HttpEvent<T>> {
    return this.http.post<T>(`${API}/${path}`, body, { reportProgress: true, observe: 'events' });
  }
  patch<T>(path: string, body: unknown): Observable<T> { return this.http.patch<T>(`${API}/${path}`, body); }
  put<T>(path: string, body: unknown): Observable<T> { return this.http.put<T>(`${API}/${path}`, body); }
  delete(path: string): Observable<void> { return this.http.delete<void>(`${API}/${path}`); }
}
