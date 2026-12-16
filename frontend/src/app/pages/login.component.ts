import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService, errMsg, fieldErrors } from '../core';
import { LogoComponent } from '../ui';

@Component({
  selector: 'sg-login',
  standalone: true,
  imports: [FormsModule, LogoComponent],
  template: `
    <div class="auth">
      <section class="auth-brand">
        <sg-logo [size]="26" class="light" />
        <div class="auth-hero">
          <h1>Ship smarter.<br />Catch delays before they happen.</h1>
          <p>ShipGuard scores every shipment for delay and risk before it is routed, sends doubtful ones to a human reviewer and reconciles what carriers bill you.</p>
          <ul>
            <li>◆ AI delay & risk prediction with explainable factors</li>
            <li>◆ Role-based access and a complete audit trail</li>
            <li>◆ Idempotent bookings and signed carrier webhooks</li>
            <li>◆ Invoice reconciliation: matched, unmatched, discrepancy</li>
          </ul>
          <div class="bands" aria-hidden="true">
            <span class="b ok">AUTO-ROUTE <small>0.00-0.29</small></span>
            <span class="b warn">REVIEW <small>0.30-0.69</small></span>
            <span class="b bad">HOLD <small>0.70-1.00</small></span>
          </div>
        </div>
        <small class="auth-foot">Logistics simulation: demo data only, no real shipments.</small>
      </section>

      <section class="auth-form">
        <form class="auth-card" (ngSubmit)="submit()" novalidate>
          <div class="auth-tabs">
            <button type="button" [class.on]="mode === 'login'" (click)="setMode('login')">Sign in</button>
            <button type="button" [class.on]="mode === 'register'" (click)="setMode('register')">Create organization</button>
          </div>
          <h2>{{ mode === 'login' ? 'Welcome back' : 'Start in SANDBOX' }}</h2>
          <p class="muted">{{ mode === 'login' ? 'Sign in to your ShipGuard workspace.' : 'Create a shipper organization and its first admin user.' }}</p>

          @if (mode === 'register') {
            <label>Organization name<input name="org" [(ngModel)]="form.organizationName" placeholder="Northwind Logistics" /></label>
            <label>Your full name<input name="full" [(ngModel)]="form.fullName" placeholder="Sofia Martin" /></label>
          }
          <label>Email<input id="email" name="email" type="email" [(ngModel)]="form.email" placeholder="you@company.com" autocomplete="email" /></label>
          <label>Password<input id="password" name="password" type="password" [(ngModel)]="form.password" [placeholder]="mode === 'register' ? '8+ characters, letter and number' : 'Your password'" autocomplete="current-password" /></label>

          @if (error) {
            <div class="form-error" role="alert">{{ error }}
              @if (hasFields) { <ul>@for (f of fieldList; track f) { <li>{{ f }}</li> }</ul> }
            </div>
          }

          <button class="btn primary block" type="submit" [disabled]="busy">{{ busy ? 'Please wait...' : mode === 'login' ? 'Sign in' : 'Create organization' }} →</button>

          @if (mode === 'login') {
            <div class="demo-box">
              <span>Try a demo account <small>(password Demo&#64;1234)</small></span>
              <div>@for (d of demo; track d[1]) { <button type="button" [disabled]="busy" (click)="quick(d[1])">{{ d[0] }}</button> }</div>
            </div>
          }
        </form>
      </section>
    </div>
  `,
})
export class LoginComponent {
  private auth = inject(AuthService);
  private router = inject(Router);

  mode: 'login' | 'register' = 'login';
  form = { organizationName: '', fullName: '', email: '', password: '' };
  error = '';
  fieldList: string[] = [];
  busy = false;
  demo = [['Shipper admin', 'admin@shipguard.demo'], ['Operator', 'operator@shipguard.demo'], ['Risk reviewer', 'reviewer@shipguard.demo'], ['Support', 'support@shipguard.demo'], ['Platform admin', 'platform@shipguard.demo']];

  get hasFields() { return this.fieldList.length > 0; }
  setMode(m: 'login' | 'register') { this.mode = m; this.error = ''; this.fieldList = []; }
  quick(email: string) { this.form.email = email; this.form.password = 'Demo@1234'; this.mode = 'login'; this.submit(); }

  async submit() {
    this.busy = true; this.error = ''; this.fieldList = [];
    try {
      if (this.mode === 'login') await this.auth.login(this.form.email, this.form.password);
      else await this.auth.registerTenant(this.form);
      await this.router.navigateByUrl('/dashboard');
    } catch (e) {
      this.error = errMsg(e);
      this.fieldList = Object.values(fieldErrors(e));
      if (this.fieldList.length) this.error = 'Please check the form';
    } finally { this.busy = false; }
  }
}
