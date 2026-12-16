import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, AuthService, ToastService, errMsg, fieldErrors, roleLabel } from '../core';
import { ApiKey, Carrier, Role, TeamMember, Tenant } from '../models';
import { AvatarComponent, EmptyComponent, EnvBadgeComponent, IdChipComponent, ModalComponent, RoleBadgeComponent, SkeletonComponent } from '../ui';

const ROLES: Role[] = ['SHIPPER_ADMIN', 'SHIPPER_OPERATOR', 'RISK_REVIEWER', 'SUPPORT', 'PLATFORM_ADMIN'];

@Component({
  selector: 'sg-settings',
  standalone: true,
  imports: [FormsModule, DatePipe, DecimalPipe, AvatarComponent, EmptyComponent, EnvBadgeComponent, IdChipComponent, ModalComponent, RoleBadgeComponent, SkeletonComponent],
  template: `
    <div class="page-head"><div><h1>Settings</h1><p>Your account, your organization and its integrations.</p></div></div>
    <div class="tabs" role="tablist">
      @for (t of tabs(); track t[0]) { <button role="tab" [class.on]="tab === t[0]" (click)="tab = t[0]">{{ t[1] }}</button> }
    </div>

    @if (tab === 'profile') {
      <div class="grid-2">
        <section class="card">
          <header class="card-head"><h3>Your account</h3></header>
          <div class="profile"><sg-avatar [name]="user()?.fullName ?? ''" [size]="64" /><div><b>{{ user()?.fullName }}</b><span>{{ user()?.email }}</span><sg-role [role]="user()?.role ?? ''" /></div></div>
          <dl class="facts">
            <div><dt>User ID</dt><dd><sg-id [value]="user()?.id" /></dd></div>
            <div><dt>Role</dt><dd>{{ roleLabel(user()?.role ?? '') }}</dd></div>
            <div><dt>Last sign-in</dt><dd>{{ user()?.lastLoginAt | date: 'MMM d, HH:mm' }}</dd></div>
          </dl>
        </section>
        <section class="card">
          <header class="card-head"><h3>Shipper organization (tenant)</h3></header>
          @if (!tenant()) { <sg-skeleton [rows]="3" /> } @else {
            <div class="profile"><div class="merchant-logo">{{ tenant()!.name[0] }}</div><div><b>{{ tenant()!.name }}</b><span class="mono">{{ tenant()!.shortId }}</span><sg-env [env]="tenant()!.environment" /></div></div>
            <dl class="facts">
              <div><dt>Tenant ID</dt><dd><sg-id [value]="tenant()!.id" /></dd></div>
              <div><dt>Team size</dt><dd>{{ tenant()!.userCount }} users</dd></div>
              <div><dt>Created</dt><dd>{{ tenant()!.createdAt | date: 'MMM d, y' }}</dd></div>
              <div><dt>Environment</dt><dd>{{ tenant()!.environment === 'SANDBOX' ? 'Sandbox: simulated carriers, test data' : 'Production' }}</dd></div>
            </dl>
          }
        </section>
      </div>
    }

    @if (tab === 'team') {
      <section class="card">
        <header class="card-head"><h3>Team members</h3>@if (admin) { <button class="btn primary sm" (click)="adding = true">+ Add user</button> }</header>
        @if (!team()) { <sg-skeleton [rows]="4" /> } @else {
          <div class="table-wrap"><table class="table static">
            <thead><tr><th>User</th><th>Role</th><th>Status</th><th>Last sign-in</th></tr></thead>
            <tbody>
              @for (u of team(); track u.id) {
                <tr>
                  <td><div class="who"><sg-avatar [name]="u.fullName" [size]="32" /><div><b>{{ u.fullName }}</b><small>{{ u.email }}</small></div></div></td>
                  <td>@if (admin && u.id !== user()?.id) { <select [ngModel]="u.role" (ngModelChange)="patch(u, { role: $event })" [name]="'r' + u.id" [attr.aria-label]="'Role of ' + u.fullName">@for (r of roles; track r) { <option [value]="r">{{ roleLabel(r) }}</option> }</select> } @else { <sg-role [role]="u.role" /> }</td>
                  <td>@if (admin && u.id !== user()?.id) { <button class="link-btn" (click)="patch(u, { active: !u.active })"><span class="badge" [class]="'badge ' + (u.active ? 'success' : 'neutral')"><i></i>{{ u.active ? 'Active' : 'Disabled' }}</span></button> } @else { <span class="badge" [class]="'badge ' + (u.active ? 'success' : 'neutral')"><i></i>{{ u.active ? 'Active' : 'Disabled' }}</span> }</td>
                  <td class="muted">{{ u.lastLoginAt | date: 'MMM d, HH:mm' }}</td>
                </tr>
              }
            </tbody>
          </table></div>
        }
      </section>
    }

    @if (tab === 'keys') {
      <section class="card">
        <header class="card-head"><h3>API keys</h3><small class="muted">Keys are shown once; only a hash is stored.</small></header>
        <form class="inline-form" (ngSubmit)="createKey()"><input name="kn" [(ngModel)]="keyName" placeholder="Key name, e.g. ERP integration" maxlength="80" required /><button class="btn primary">Create key</button></form>
        @if (!keys()) { <sg-skeleton [rows]="2" /> } @else if (keys()!.length === 0) { <sg-empty title="No API keys" text="Create a key for your server integration." /> } @else {
          <ul class="keys">@for (k of keys(); track k.id) { <li>🔑<div><b>{{ k.name }}</b><small class="mono">{{ k.prefix }}••••••••</small></div><span class="muted">{{ k.createdAt | date: 'MMM d, HH:mm' }}</span>
            @if (k.revoked) { <span class="badge neutral">Revoked</span> } @else { <button class="icon-btn" (click)="revoke(k)" aria-label="Revoke key">🗑</button> }</li> }</ul>
        }
        @if (secret) {
          <sg-modal title="Copy your new API key" (closed)="secret = ''">
            <p class="muted">This is the only time the full key is shown. Store it somewhere safe.</p>
            <div class="secret"><code>{{ secret }}</code></div>
          </sg-modal>
        }
      </section>
    }

    @if (tab === 'webhooks') {
      <div class="grid-2">
        <section class="card">
          <header class="card-head"><h3>Your webhook endpoint</h3></header>
          <form class="form" (ngSubmit)="saveWebhook()">
            <label>URL that receives ShipGuard events<input name="wh" [(ngModel)]="webhookUrl" placeholder="https://erp.example.com/shipguard/events" /></label>
            <button class="btn primary">Save</button>
          </form>
        </section>
        <section class="card">
          <header class="card-head"><h3>Carriers → ShipGuard</h3></header>
          <p class="muted">Each carrier calls its own public endpoint. Requests are accepted only with a valid HMAC signature, and each event id is processed once.</p>
          <ul class="keys">
            @for (c of carriers(); track c.id) {
              <li><div><b>{{ c.name }}</b><small class="mono">POST {{ origin }}/api/webhooks/carrier/{{ c.id }}</small><small>reliability {{ c.reliabilityScore * 100 | number: '1.0-0' }}% · {{ c.ratePerKm }}/km</small></div>
                @if (admin) { <button class="btn sm" (click)="showSecret(c)">Secret</button> }</li>
            }
          </ul>
          <dl class="facts">
            <div><dt>Signature header</dt><dd class="mono">X-ShipGuard-Signature: t=…,v1=…</dd></div>
            <div><dt>Algorithm</dt><dd>HMAC-SHA256 of "t.payload", 5 min tolerance</dd></div>
            <div><dt>De-duplication</dt><dd>Redis SET NX + database record</dd></div>
          </dl>
          <p class="hint">In SANDBOX use "Send carrier event" on a booked shipment to exercise this whole path.</p>
        </section>
      </div>
      @if (secretCarrier) {
        <sg-modal [title]="'Webhook secret · ' + secretCarrier.name" (closed)="secretCarrier = null">
          <p class="muted">Used by this carrier to sign its events. This view is written to the audit log.</p>
          <div class="secret"><code>{{ carrierSecret }}</code></div>
        </sg-modal>
      }
    }

    @if (adding) {
      <sg-modal title="Add a team member" (closed)="adding = false">
        <form class="form" (ngSubmit)="addUser()">
          <label>Full name<input name="fn" [(ngModel)]="nu.fullName" required /></label>
          <label>Email<input name="em" type="email" [(ngModel)]="nu.email" required /></label>
          <label>Temporary password<input name="pw" type="password" [(ngModel)]="nu.password" required />@if (addErrors['password']) { <em class="err">{{ addErrors['password'] }}</em> }</label>
          <label>Role<select name="ro" [(ngModel)]="nu.role">@for (r of roles; track r) { <option [value]="r">{{ roleLabel(r) }}</option> }</select></label>
          @if (addError) { <div class="form-error">{{ addError }}</div> }
          <button class="btn primary block">Create user</button>
        </form>
      </sg-modal>
    }
  `,
})
export class SettingsComponent implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  private auth = inject(AuthService);

  user = this.auth.user;
  roles = ROLES;
  roleLabel = roleLabel;
  origin = location.origin;
  tab = 'profile';
  admin = this.auth.can('SHIPPER_ADMIN', 'PLATFORM_ADMIN');

  tenant = signal<Tenant | null>(null);
  team = signal<TeamMember[] | null>(null);
  keys = signal<ApiKey[] | null>(null);
  carriers = signal<Carrier[]>([]);

  adding = false; addError = ''; addErrors: Record<string, string> = {};
  nu = { fullName: '', email: '', password: '', role: 'SHIPPER_OPERATOR' as Role };
  keyName = ''; secret = '';
  webhookUrl = '';
  secretCarrier: Carrier | null = null; carrierSecret = '';

  tabs = () => {
    const t: [string, string][] = [['profile', 'Profile & organization']];
    if (this.auth.can('SHIPPER_ADMIN', 'PLATFORM_ADMIN', 'SUPPORT')) t.push(['team', 'Team & roles']);
    if (this.admin) t.push(['keys', 'API keys'], ['webhooks', 'Carriers & webhooks']);
    return t;
  };

  ngOnInit() {
    this.api.tenant().subscribe((t) => { this.tenant.set(t); this.webhookUrl = t.webhookUrl ?? ''; });
    if (this.auth.can('SHIPPER_ADMIN', 'PLATFORM_ADMIN', 'SUPPORT')) this.loadTeam();
    if (this.admin) this.loadKeys();
    this.api.carriers().subscribe((c) => this.carriers.set(c));
  }

  loadTeam() { this.api.team().subscribe((t) => this.team.set(t)); }
  loadKeys() { this.api.keys().subscribe((k) => this.keys.set(k)); }

  patch(u: TeamMember, body: { role?: Role; active?: boolean }) {
    this.api.updateUser(u.id, body).subscribe({ next: () => { this.toast.show('User updated and logged in the audit trail', 'success'); this.loadTeam(); }, error: (e) => { this.toast.show(errMsg(e), 'error'); this.loadTeam(); } });
  }

  addUser() {
    this.addError = ''; this.addErrors = {};
    this.api.createUser(this.nu).subscribe({
      next: () => { this.adding = false; this.nu = { fullName: '', email: '', password: '', role: 'SHIPPER_OPERATOR' }; this.loadTeam(); },
      error: (e) => { this.addErrors = fieldErrors(e); this.addError = Object.keys(this.addErrors).length ? '' : errMsg(e); },
    });
  }

  createKey() {
    this.api.createKey(this.keyName).subscribe({ next: (r) => { this.secret = r.secret; this.keyName = ''; this.loadKeys(); }, error: (e) => this.toast.show(errMsg(e), 'error') });
  }
  revoke(k: ApiKey) { this.api.revokeKey(k.id).subscribe(() => { this.toast.show('Key revoked', 'success'); this.loadKeys(); }); }

  saveWebhook() {
    this.api.setWebhook(this.webhookUrl).subscribe({ next: () => this.toast.show('Webhook endpoint saved', 'success'), error: (e) => this.toast.show(Object.values(fieldErrors(e))[0] ?? errMsg(e), 'error') });
  }

  showSecret(c: Carrier) {
    this.api.carrierSecret(c.id).subscribe({ next: (r) => { this.carrierSecret = r.secret; this.secretCarrier = c; }, error: (e) => this.toast.show(errMsg(e), 'error') });
  }
}
