// Core services: authentication, API client, toasts, HTTP interceptor, route guards and small helpers.
import { Injectable, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpInterceptorFn, HttpParams, HttpRequest } from '@angular/common/http';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, firstValueFrom, from, switchMap, throwError } from 'rxjs';
import * as M from './models';

const REFRESH_KEY = 'shipguard.refresh';

// ---------------------------------------------------------------- auth
@Injectable({ providedIn: 'root' })
export class AuthService {
  private http = inject(HttpClient);
  user = signal<M.UserProfile | null>(null);
  accessToken: string | null = null;
  private refreshing: Promise<boolean> | null = null;
  private ready: Promise<void> | null = null;

  /** Resolves when the saved session (if any) has been restored. Called by the route guards. */
  whenReady(): Promise<void> {
    this.ready ??= this.hasRefresh() ? this.refresh().then(() => undefined) : Promise.resolve();
    return this.ready;
  }

  hasRefresh(): boolean { return !!localStorage.getItem(REFRESH_KEY); }

  private accept(r: M.AuthResponse): M.UserProfile {
    this.accessToken = r.accessToken;
    localStorage.setItem(REFRESH_KEY, r.refreshToken);
    this.user.set(r.user);
    return r.user;
  }

  /** One refresh at a time, even when several requests fail together. */
  refresh(): Promise<boolean> {
    if (!this.refreshing) {
      const token = localStorage.getItem(REFRESH_KEY);
      this.refreshing = !token
        ? Promise.resolve(false)
        : firstValueFrom(this.http.post<M.AuthResponse>('/api/auth/refresh', { refreshToken: token }))
            .then((r) => { this.accept(r); return true; })
            .catch(() => { this.clear(); return false; })
            .finally(() => { this.refreshing = null; });
    }
    return this.refreshing;
  }

  async login(email: string, password: string) {
    return this.accept(await firstValueFrom(this.http.post<M.AuthResponse>('/api/auth/login', { email, password })));
  }

  async registerTenant(body: { organizationName: string; fullName: string; email: string; password: string }) {
    return this.accept(await firstValueFrom(this.http.post<M.AuthResponse>('/api/auth/register-tenant', body)));
  }

  async logout() {
    const token = localStorage.getItem(REFRESH_KEY);
    try { if (token) await firstValueFrom(this.http.post('/api/auth/logout', { refreshToken: token })); } catch { /* ignore */ }
    this.clear();
  }

  clear() {
    this.accessToken = null;
    localStorage.removeItem(REFRESH_KEY);
    this.user.set(null);
  }

  /** can('SHIPPER_ADMIN', 'PLATFORM_ADMIN') -> does the current user have one of these roles? */
  can(...roles: M.Role[]): boolean {
    const u = this.user();
    return !!u && roles.includes(u.role);
  }
}

// ---------------------------------------------------------------- toasts
export interface Toast { id: number; kind: 'success' | 'error' | 'warning' | 'info'; title?: string; message: string; }

@Injectable({ providedIn: 'root' })
export class ToastService {
  items = signal<Toast[]>([]);
  private n = 0;
  show(message: string, kind: Toast['kind'] = 'info', title?: string) {
    const id = ++this.n;
    this.items.update((l) => [...l, { id, kind, title, message }]);
    setTimeout(() => this.dismiss(id), 5000);
  }
  dismiss(id: number) { this.items.update((l) => l.filter((t) => t.id !== id)); }
}

// ---------------------------------------------------------------- HTTP interceptor
/** Adds the correlation id and the bearer token; on a 401 it refreshes the token once and retries. */
export const apiInterceptor: HttpInterceptorFn = (req, next) => {
  const base = req.clone({ setHeaders: { 'X-Correlation-Id': crypto.randomUUID() } });
  if (!req.url.startsWith('/api/') || req.url.startsWith('/api/auth/')) return next(base);

  const auth = inject(AuthService);
  const router = inject(Router);
  const withToken = (r: HttpRequest<unknown>) => (auth.accessToken ? r.clone({ setHeaders: { Authorization: `Bearer ${auth.accessToken}` } }) : r);

  return next(withToken(base)).pipe(
    catchError((err: HttpErrorResponse) => {
      if (err.status === 401 && auth.hasRefresh()) {
        return from(auth.refresh()).pipe(
          switchMap((ok) => {
            if (ok) return next(withToken(base));
            router.navigateByUrl('/login');
            return throwError(() => err);
          }),
        );
      }
      return throwError(() => err);
    }),
  );
};

// ---------------------------------------------------------------- guards
export const authGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.whenReady();
  return auth.user() ? true : router.createUrlTree(['/login']);
};

export const guestGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.whenReady();
  return auth.user() ? router.createUrlTree(['/dashboard']) : true;
};

export const roleGuard = (...roles: M.Role[]): CanActivateFn => async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.whenReady();
  return auth.can(...roles) ? true : router.createUrlTree(['/dashboard']);
};

// ---------------------------------------------------------------- API client
const params = (p: Record<string, unknown>) => {
  const o: Record<string, string> = {};
  Object.entries(p).forEach(([k, v]) => { if (v !== undefined && v !== null && v !== '') o[k] = String(v); });
  return new HttpParams({ fromObject: o });
};

@Injectable({ providedIn: 'root' })
export class ApiService {
  private http = inject(HttpClient);

  dashboard() { return this.http.get<M.Dashboard>('/api/dashboard/summary'); }
  seedDemo() { return this.http.post<{ created: number }>('/api/demo/seed', {}); }

  shipments(p: { page?: number; size?: number; status?: string; band?: string; q?: string }) { return this.http.get<M.Paged<M.Shipment>>('/api/shipments', { params: params(p) }); }
  shipment(id: string) { return this.http.get<M.Shipment>(`/api/shipments/${id}`); }
  createShipment(body: unknown, key: string) {
    return this.http.post<M.Shipment>('/api/shipments', body, { headers: { 'Idempotency-Key': key }, observe: 'response' });
  }
  cancelShipment(id: string) { return this.http.post<M.Shipment>(`/api/shipments/${id}/cancel`, {}); }
  simulate(id: string, type: string, duplicate: boolean) {
    return this.http.post<{ first: string; second: string | null }>(`/api/shipments/${id}/simulate-tracking`, {}, { params: params({ type, duplicate }) });
  }
  carriers() { return this.http.get<M.Carrier[]>('/api/carriers'); }
  cities() { return this.http.get<M.City[]>('/api/meta/cities'); }
  carrierSecret(id: string) { return this.http.get<{ carrierId: string; secret: string }>(`/api/carriers/${id}/webhook-secret`); }

  assessments(p: { page?: number; size?: number; band?: string; reviewStatus?: string }) { return this.http.get<M.Paged<M.Assessment>>('/api/risk/assessments', { params: params(p) }); }
  assessment(id: string) { return this.http.get<M.Assessment>(`/api/risk/assessments/${id}`); }
  decide(id: string, decision: 'APPROVE' | 'HOLD', note: string) { return this.http.post<M.Assessment>(`/api/risk/review-queue/${id}/decision`, { decision, note }); }
  score(body: unknown) { return this.http.post<M.ScoreResponse>('/api/risk/score', body); }
  model() { return this.http.get<M.ModelInfo>('/api/risk/model'); }

  invoices(p: { page?: number; size?: number }) { return this.http.get<M.Paged<M.Invoice>>('/api/carrier-invoices', { params: params(p) }); }
  recon(p: { page?: number; size?: number; status?: string }) { return this.http.get<M.Paged<M.ReconRecord>>('/api/reconciliation', { params: params(p) }); }
  reconCounts() { return this.http.get<M.ReconCounts>('/api/reconciliation/counts'); }
  runRecon() { return this.http.post<{ invoicesCreated: number; matched: number; discrepancies: number; unmatched: number }>('/api/reconciliation/run', {}); }

  notifications(p: { page?: number; size?: number; unreadOnly?: boolean }) { return this.http.get<M.Paged<M.Notice>>('/api/notifications', { params: params(p) }); }
  unread() { return this.http.get<{ count: number }>('/api/notifications/unread-count'); }
  markRead(id: string) { return this.http.post<M.Notice>(`/api/notifications/${id}/read`, {}); }
  readAll() { return this.http.post('/api/notifications/read-all', {}); }

  tenant() { return this.http.get<M.Tenant>('/api/tenants/me'); }
  setWebhook(webhookUrl: string) { return this.http.put<M.Tenant>('/api/tenants/me/webhook', { webhookUrl }); }
  team() { return this.http.get<M.TeamMember[]>('/api/users'); }
  createUser(body: unknown) { return this.http.post<M.TeamMember>('/api/auth/register', body); }
  updateUser(id: string, body: unknown) { return this.http.patch<M.TeamMember>(`/api/users/${id}`, body); }
  keys() { return this.http.get<M.ApiKey[]>('/api/api-keys'); }
  createKey(name: string) { return this.http.post<{ key: M.ApiKey; secret: string }>('/api/api-keys', { name }); }
  revokeKey(id: string) { return this.http.delete<M.ApiKey>(`/api/api-keys/${id}`); }
  audit(p: { page?: number; size?: number; q?: string }) { return this.http.get<M.Paged<M.Audit>>('/api/audit-logs', { params: params(p) }); }
}

// ---------------------------------------------------------------- helpers
/** Human-readable message from a ProblemDetails / validation error response. */
export function errMsg(e: unknown): string {
  const x = e as HttpErrorResponse;
  const body = x?.error;
  if (body?.errors) return (Object.values(body.errors) as string[][]).flat().join(' ');
  return body?.detail || body?.title || x?.message || 'Something went wrong';
}

export function fieldErrors(e: unknown): Record<string, string> {
  const errs = (e as HttpErrorResponse)?.error?.errors as Record<string, string[]> | undefined;
  const out: Record<string, string> = {};
  if (errs) for (const [k, v] of Object.entries(errs)) out[k.charAt(0).toLowerCase() + k.slice(1)] = v[0];
  return out;
}

export const initials = (name = '') => name.split(/[\s-]+/).filter(Boolean).slice(0, 2).map((s) => s[0].toUpperCase()).join('');
export const roleLabel = (r = '') => r.replace(/_/g, ' ').toLowerCase().replace(/\b\w/g, (c) => c.toUpperCase());
export const label = (s = '') => s.replace(/_/g, ' ');
export const money = (v: number | null | undefined, cur = 'EUR') => new Intl.NumberFormat('en-US', { style: 'currency', currency: cur }).format(Number(v ?? 0));
export const pct = (n: number | null | undefined) => `${(Number(n ?? 0) * 100).toFixed(1)}%`;
export const ago = (iso: string) => {
  const s = Math.max(1, Math.round((Date.now() - new Date(iso).getTime()) / 1000));
  if (s < 60) return `${s}s ago`;
  if (s < 3600) return `${Math.round(s / 60)}m ago`;
  if (s < 86400) return `${Math.round(s / 3600)}h ago`;
  return `${Math.round(s / 86400)}d ago`;
};
