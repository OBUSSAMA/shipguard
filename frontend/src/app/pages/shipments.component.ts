import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, EventEmitter, Input, OnInit, Output, forwardRef, inject, signal } from '@angular/core';
import { LowerCasePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiService, AuthService, ToastService, errMsg, fieldErrors } from '../core';
import { Carrier, City, Paged, Shipment } from '../models';
import { DrawerComponent, EmptyComponent, EnvBadgeComponent, GaugeComponent, IdChipComponent, LabelPipe, ModalComponent, MoneyPipe, PagerComponent, RiskChipComponent, SkeletonComponent, StatusComponent } from '../ui';

const STATUSES = ['CREATED', 'BOOKED', 'PICKED_UP', 'IN_TRANSIT', 'DELIVERED', 'DELAYED', 'HELD', 'CANCELLED', 'RETURNED'];
const EVENTS = ['picked_up', 'in_transit', 'delayed', 'delivered', 'returned'];

@Component({
  selector: 'sg-shipments',
  standalone: true,
  imports: [FormsModule, DatePipe, DecimalPipe, MoneyPipe, LabelPipe, StatusComponent, RiskChipComponent, SkeletonComponent, EmptyComponent, PagerComponent, ModalComponent, forwardRef(() => ShipmentDetailComponent)],
  template: `
    <div class="page-head">
      <div><h1>Shipments</h1><p>Every shipment, its risk decision and its full tracking timeline.</p></div>
      <div class="page-actions">@if (auth.can('SHIPPER_ADMIN', 'SHIPPER_OPERATOR', 'PLATFORM_ADMIN')) { <button class="btn primary" (click)="openCreate()">+ New shipment</button> }</div>
    </div>

    <section class="card">
      <div class="filters">
        <label class="search"><input placeholder="Search reference, tracking number, city" [(ngModel)]="q" (ngModelChange)="searchChanged()" name="q" /></label>
        <select [(ngModel)]="status" (ngModelChange)="reset()" name="status" aria-label="Status"><option value="">All statuses</option>@for (s of statuses; track s) { <option [value]="s">{{ s | label }}</option> }</select>
        <select [(ngModel)]="band" (ngModelChange)="reset()" name="band" aria-label="Risk band"><option value="">All risk bands</option><option value="AUTO_ROUTE">Auto-route</option><option value="REVIEW">Review</option><option value="HOLD">Hold</option></select>
      </div>

      @if (error()) {
        <sg-empty [danger]="true" title="Something went wrong" [text]="error()!"><button class="btn" (click)="load()">Try again</button></sg-empty>
      } @else if (loading() && !page()) {
        <sg-skeleton [rows]="8" />
      } @else if (page()!.items.length === 0) {
        <sg-empty title="No shipments match" text="Try a different filter, or book a new shipment." />
      } @else {
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Reference</th><th>Route</th><th>Carrier</th><th>Status</th><th>Risk</th><th class="right">Quote</th><th>Created</th></tr></thead>
            <tbody>
              @for (s of page()!.items; track s.id) {
                <tr (click)="selected = s.id" tabindex="0" (keydown.enter)="selected = s.id">
                  <td><b class="mono">{{ s.reference }}</b><small>{{ s.trackingNumber || 'no tracking yet' }}</small></td>
                  <td>{{ s.originCity }} → {{ s.destinationCity }}<small>{{ s.distanceKm | number: '1.0-0' }} km · {{ s.weightKg }} kg</small></td>
                  <td>{{ s.carrierName }}</td>
                  <td><sg-status [value]="s.status" /></td>
                  <td><div class="risk-cell"><sg-risk [score]="s.riskScore" />@if (s.riskBand) { <sg-status [value]="s.riskBand" /> }</div></td>
                  <td class="right"><b>{{ s.quotedPrice | money: s.currency }}</b></td>
                  <td class="muted">{{ s.createdAt | date: 'MMM d, HH:mm' }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <sg-pager [page]="page()!.page" [totalPages]="page()!.totalPages" [total]="page()!.total" (changed)="goto($event)" />
      }
    </section>

    @if (selected) { <sg-shipment-detail [id]="selected" (closed)="selected = ''" (changed)="load()" /> }

    @if (creating) {
      <sg-modal title="New shipment" [width]="620" (closed)="creating = false">
        @if (!result()) {
          <form class="form" (ngSubmit)="submit()" novalidate>
            <div class="row2">
              <label>Origin<select name="o" [(ngModel)]="form.originCity">@for (c of cities; track c.name) { <option [value]="c.name">{{ c.name }}, {{ c.country }}</option> }</select></label>
              <label>Destination<select name="d" [(ngModel)]="form.destinationCity">@for (c of cities; track c.name) { <option [value]="c.name">{{ c.name }}, {{ c.country }}</option> }</select></label>
            </div>
            <div class="row3">
              <label>Weight (kg)<input name="w" type="number" min="0.1" [(ngModel)]="form.weightKg" />@if (errors['weightKg']) { <em class="err">{{ errors['weightKg'] }}</em> }</label>
              <label>Declared value<input name="v" type="number" min="1" [(ngModel)]="form.declaredValue" />@if (errors['declaredValue']) { <em class="err">{{ errors['declaredValue'] }}</em> }</label>
              <label>Currency<select name="c" [(ngModel)]="form.currency"><option>EUR</option><option>USD</option><option>GBP</option><option>MAD</option></select></label>
            </div>
            <div class="row3">
              <label>Length (cm)<input name="l" type="number" [(ngModel)]="form.lengthCm" /></label>
              <label>Width (cm)<input name="wi" type="number" [(ngModel)]="form.widthCm" /></label>
              <label>Height (cm)<input name="h" type="number" [(ngModel)]="form.heightCm" /></label>
            </div>
            <div class="row2">
              <label>Service level<select name="sl" [(ngModel)]="form.serviceLevel"><option value="ECONOMY">Economy</option><option value="STANDARD">Standard</option><option value="EXPRESS">Express</option></select></label>
              <label>Carrier<select name="ca" [(ngModel)]="carrierId"><option value="">Automatic (most reliable)</option>@for (c of carriers; track c.id) { <option [value]="c.id">{{ c.name }} · reliability {{ c.reliabilityScore * 100 | number: '1.0-0' }}%</option> }</select></label>
            </div>
            <div class="idem"><span>Idempotency-Key</span><code>{{ key }}</code><button type="button" class="link-btn" (click)="key = newKey()">new key</button></div>
            <p class="hint">Sandbox tips: a short light parcel is auto-routed. Try Casablanca → Dubai, 1000 kg, value 200000 with Sahara Cargo to see a HOLD.</p>
            @if (formError) { <div class="form-error" role="alert">{{ formError }}</div> }
            <button class="btn primary block" [disabled]="busy">{{ busy ? 'Scoring risk...' : 'Create shipment' }}</button>
          </form>
        } @else {
          <div class="result">
            <div class="result-icon" [class]="'result-icon ' + (result()!.riskBand ?? '').toLowerCase()">{{ result()!.status === 'HELD' ? '⛔' : result()!.status === 'CREATED' ? '👁' : '✔' }}</div>
            <h4>{{ result()!.status === 'CREATED' ? 'Sent to risk review' : result()!.status === 'HELD' ? 'Shipment held' : 'Shipment booked' }}</h4>
            <p class="muted">{{ result()!.reference }} · {{ result()!.originCity }} → {{ result()!.destinationCity }}</p>
            <div class="result-row"><span>Risk score</span><sg-risk [score]="result()!.riskScore" />@if (result()!.riskBand) { <sg-status [value]="result()!.riskBand" /> }</div>
            <div class="result-row"><span>Status</span><sg-status [value]="result()!.status" /></div>
            @if (result()!.holdReason) { <div class="alert danger-soft">{{ result()!.holdReason }}</div> }
            @if (replayed) { <span class="badge info">Replayed response</span> }
            <div class="result-actions"><button class="btn" (click)="submit()" [disabled]="busy">Retry with the same key</button><button class="btn primary" (click)="creating = false">Done</button></div>
            <p class="hint">"Retry with the same key" proves idempotency: you get the same shipment back, never a duplicate booking.</p>
          </div>
        }
      </sg-modal>
    }
  `,
})
export class ShipmentsComponent implements OnInit {
  private api = inject(ApiService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private toast = inject(ToastService);
  auth = inject(AuthService);

  statuses = STATUSES;
  page = signal<Paged<Shipment> | null>(null);
  loading = signal(true);
  error = signal<string | null>(null);
  q = ''; status = ''; band = ''; pageNo = 0;
  selected = '';
  private timer: ReturnType<typeof setTimeout> | undefined;

  creating = false; busy = false; formError = ''; errors: Record<string, string> = {};
  cities: City[] = []; carriers: Carrier[] = []; carrierId = '';
  key = this.newKey();
  result = signal<Shipment | null>(null);
  replayed = false;
  form = { originCity: 'Casablanca', destinationCity: 'Paris', weightKg: 12, lengthCm: 40, widthCm: 30, heightCm: 20, declaredValue: 500, currency: 'EUR', serviceLevel: 'STANDARD' };

  ngOnInit() {
    this.load();
    if (this.route.snapshot.queryParamMap.get('new')) { this.openCreate(); this.router.navigate([], { queryParams: {} }); }
  }

  newKey() { return crypto.randomUUID(); }
  searchChanged() { clearTimeout(this.timer); this.timer = setTimeout(() => this.reset(), 300); }
  reset() { this.pageNo = 0; this.load(); }
  goto(p: number) { this.pageNo = p; this.load(); }

  load() {
    this.loading.set(true); this.error.set(null);
    this.api.shipments({ page: this.pageNo, size: 12, status: this.status, band: this.band, q: this.q }).subscribe({
      next: (p) => { this.page.set(p); this.loading.set(false); },
      error: (e) => { this.error.set(errMsg(e)); this.loading.set(false); },
    });
  }

  openCreate() {
    this.creating = true; this.result.set(null); this.formError = ''; this.errors = {}; this.key = this.newKey();
    this.api.cities().subscribe((c) => (this.cities = c));
    this.api.carriers().subscribe((c) => (this.carriers = c));
  }

  submit() {
    this.busy = true; this.formError = ''; this.errors = {};
    const body = { ...this.form, carrierId: this.carrierId || null };
    this.api.createShipment(body, this.key).subscribe({
      next: (res) => {
        this.busy = false;
        this.result.set(res.body);
        this.replayed = res.headers.get('Idempotent-Replay') === 'true';
        if (this.replayed) this.toast.show('Same Idempotency-Key: the ORIGINAL shipment was returned, nothing was booked twice.', 'success', 'Replay detected');
        this.load();
      },
      error: (e) => { this.busy = false; this.errors = fieldErrors(e); this.formError = Object.keys(this.errors).length ? 'Please check the highlighted fields' : errMsg(e); },
    });
  }
}

// ---------------------------------------------------------------- detail drawer
@Component({
  selector: 'sg-shipment-detail',
  standalone: true,
  imports: [FormsModule, RouterLink, DatePipe, MoneyPipe, LabelPipe, LowerCasePipe, StatusComponent, SkeletonComponent, DrawerComponent, GaugeComponent, IdChipComponent, EnvBadgeComponent, EmptyComponent],
  template: `
    <sg-drawer [title]="s()?.reference ?? 'Shipment'" [subtitle]="s() ? s()!.tenantName + ' · ' + s()!.tenantShortId : ''" (closed)="closed.emit()">
      @if (error()) { <sg-empty [danger]="true" title="Something went wrong" [text]="error()!" /> }
      @else if (!s()) { <sg-skeleton [rows]="6" /> }
      @else {
        <div class="drawer-hero">
          <div><span class="muted">{{ s()!.originCity }} → {{ s()!.destinationCity }}</span><b>{{ s()!.quotedPrice | money: s()!.currency }}</b></div>
          <div class="stack"><sg-status [value]="s()!.status" /><sg-env [env]="s()!.environment" /></div>
        </div>
        @if (s()!.holdReason) { <div class="alert danger-soft">{{ s()!.holdReason }}</div> }

        @if (s()!.riskScore !== null) {
          <div class="fraud-box">
            <sg-gauge [score]="s()!.riskScore!" [size]="170" />
            <div>@if (s()!.riskBand) { <sg-status [value]="s()!.riskBand" /> }<p class="muted">Scored synchronously before the shipment was routed.</p>
              @if (s()!.riskAssessmentId) { <a class="link" [routerLink]="['/risk', s()!.riskAssessmentId]">Open risk assessment</a> }</div>
          </div>
        }

        <dl class="facts">
          <div><dt>Carrier</dt><dd>{{ s()!.carrierName }}</dd></div>
          <div><dt>Tracking</dt><dd><sg-id [value]="s()!.trackingNumber" /></dd></div>
          <div><dt>Booked by</dt><dd>{{ s()!.createdByName || '-' }}</dd></div>
          <div><dt>Risk reviewer</dt><dd>{{ s()!.reviewedByName || '-' }}</dd></div>
          <div><dt>Weight / size</dt><dd>{{ s()!.weightKg }} kg · {{ s()!.lengthCm }}×{{ s()!.widthCm }}×{{ s()!.heightCm }} cm</dd></div>
          <div><dt>Declared value</dt><dd>{{ s()!.declaredValue | money: s()!.currency }}</dd></div>
          <div><dt>Service</dt><dd>{{ s()!.serviceLevel | label }}</dd></div>
          <div><dt>Expected delivery</dt><dd>{{ s()!.expectedDelivery | date: 'MMM d, y' }}</dd></div>
        </dl>

        @if (auth.can('SHIPPER_ADMIN', 'SHIPPER_OPERATOR', 'PLATFORM_ADMIN', 'SUPPORT')) {
          <dl class="facts ids">
            <div><dt>Idempotency key</dt><dd><sg-id [value]="s()!.idempotencyKey" /></dd></div>
            <div><dt>Correlation ID</dt><dd><sg-id [value]="s()!.correlationId" /></dd></div>
          </dl>
        }

        <h4 class="section-title">Timeline</h4>
        <ol class="timeline">
          @for (e of s()!.events ?? []; track $index) {
            <li><i></i><div><b>{{ e.type | label | lowercase }}</b><span>{{ e.message }}</span><small>{{ e.actor }}@if (e.location) { · {{ e.location }} } · {{ e.createdAt | date: 'MMM d, HH:mm' }}</small></div></li>
          }
        </ol>

        @if (auth.can('SHIPPER_ADMIN', 'SHIPPER_OPERATOR', 'PLATFORM_ADMIN')) {
          <div class="drawer-actions">
            @if (s()!.environment === 'SANDBOX' && s()!.trackingNumber && canTrack()) {
              <select [(ngModel)]="eventType" name="ev" aria-label="Carrier event">@for (e of events; track e) { <option [value]="e">Carrier: {{ e | label }}</option> }</select>
              <button class="btn" [disabled]="busy" (click)="simulate(false)">Send carrier event</button>
              <button class="btn" [disabled]="busy" (click)="simulate(true)">Send it twice</button>
            }
            @if (cancellable()) { <button class="btn danger" [disabled]="busy" (click)="cancel()">Cancel shipment</button> }
          </div>
        }
      }
    </sg-drawer>
  `,
})
export class ShipmentDetailComponent implements OnInit {
  @Input() id = '';
  @Output() closed = new EventEmitter<void>();
  @Output() changed = new EventEmitter<void>();
  private api = inject(ApiService);
  private toast = inject(ToastService);
  auth = inject(AuthService);

  s = signal<Shipment | null>(null);
  error = signal<string | null>(null);
  busy = false;
  events = EVENTS;
  eventType = 'picked_up';

  ngOnInit() { this.load(); }
  load() { this.api.shipment(this.id).subscribe({ next: (s) => { this.s.set(s); this.eventType = this.next(s.status); }, error: (e) => this.error.set(errMsg(e)) }); }
  private next(status: string) { return ({ BOOKED: 'picked_up', PICKED_UP: 'in_transit', IN_TRANSIT: 'delivered', DELAYED: 'delivered' } as Record<string, string>)[status] ?? 'picked_up'; }
  canTrack() { return ['BOOKED', 'PICKED_UP', 'IN_TRANSIT', 'DELAYED'].includes(this.s()!.status); }
  cancellable() { return ['CREATED', 'BOOKED', 'HELD'].includes(this.s()!.status); }

  simulate(duplicate: boolean) {
    this.busy = true;
    this.api.simulate(this.id, this.eventType, duplicate).subscribe({
      next: (r) => { this.busy = false; this.toast.show(duplicate ? `1st: ${r.first}, 2nd: ${r.second} (de-duplicated)` : `Carrier event ${r.first.toLowerCase()}`, r.first === 'IGNORED' ? 'warning' : 'success'); this.load(); this.changed.emit(); },
      error: (e) => { this.busy = false; this.toast.show(errMsg(e), 'error'); },
    });
  }

  cancel() {
    this.busy = true;
    this.api.cancelShipment(this.id).subscribe({
      next: () => { this.busy = false; this.toast.show('Shipment cancelled', 'success'); this.load(); this.changed.emit(); },
      error: (e) => { this.busy = false; this.toast.show(errMsg(e), 'error'); },
    });
  }
}
