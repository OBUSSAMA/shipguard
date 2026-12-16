import { LowerCasePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService, AuthService, ToastService, ago, errMsg, pct } from '../core';
import { Dashboard } from '../models';
import { AgoPipe, AreaChartComponent, BarsComponent, DonutComponent, EmptyComponent, LabelPipe, Point, SkeletonComponent } from '../ui';

@Component({
  selector: 'sg-dashboard',
  standalone: true,
  imports: [RouterLink, AreaChartComponent, DonutComponent, BarsComponent, SkeletonComponent, EmptyComponent, AgoPipe, LabelPipe, LowerCasePipe],
  template: `
    <div class="page-head">
      <div><h1>Good to see you, {{ firstName }}</h1><p>{{ user()?.tenantName }} · {{ user()?.environment }} workspace overview (last 30 days)</p></div>
      <div class="page-actions"><a class="btn primary" routerLink="/shipments" [queryParams]="{ new: 1 }">New shipment</a></div>
    </div>

    @if (error()) {
      <sg-empty [danger]="true" title="Something went wrong" [text]="error()!"><button class="btn" (click)="load()">Try again</button></sg-empty>
    } @else if (loading() || !data()) {
      <div class="kpi-grid">@for (i of [1, 2, 3, 4, 5]; track i) { <div class="skeleton" style="height: 92px; border-radius: 14px"></div> }</div>
    } @else if (data()!.totalShipments === 0) {
      <section class="card">
        <sg-empty title="No shipments yet" text="Book your first shipment, or load synthetic demo data to explore the dashboard, risk review and reconciliation.">
          @if (auth.can('SHIPPER_ADMIN', 'PLATFORM_ADMIN')) { <button class="btn primary" (click)="seed()">Load demo data</button> }
        </sg-empty>
      </section>
    } @else {
      @if (data()!.pendingReviews > 0) {
        <a routerLink="/risk" class="alert warn"><b>{{ data()!.pendingReviews }} shipment{{ data()!.pendingReviews > 1 ? 's' : '' }}</b> waiting in the risk review queue <span>Review now →</span></a>
      }

      <div class="kpi-grid">
        <div class="kpi"><div class="kpi-icon">📦</div><div><span>Shipments</span><b>{{ data()!.totalShipments }}</b><small>{{ data()!.activeShipments }} on the move</small></div></div>
        <div class="kpi success"><div class="kpi-icon">✔</div><div><span>Auto-routed</span><b>{{ pct(data()!.autoRoutedRate) }}</b><small>Low risk, booked instantly</small></div></div>
        <div class="kpi warning"><div class="kpi-icon">👁</div><div><span>Manual review</span><b>{{ pct(data()!.reviewRate) }}</b><small>{{ data()!.pendingReviews }} pending</small></div></div>
        <div class="kpi danger"><div class="kpi-icon">⛔</div><div><span>Held</span><b>{{ pct(data()!.heldRate) }}</b><small>High risk, escalated</small></div></div>
        <div class="kpi"><div class="kpi-icon">⚖</div><div><span>Reconciliation</span><b>{{ data()!.matched }} matched</b><small>{{ data()!.discrepancies }} discrepancies · {{ data()!.unmatched }} unmatched</small></div></div>
      </div>

      <div class="grid-2">
        <section class="card"><header class="card-head"><h3>Shipments over time</h3><small class="muted">Last 14 days</small></header><sg-area [data]="points()" /></section>
        <section class="card"><header class="card-head"><h3>Risk decisions</h3></header><sg-donut [data]="data()!.decisions" /></section>
      </div>

      <div class="grid-2">
        <section class="card"><header class="card-head"><h3>Risk score distribution</h3></header><sg-bars [data]="data()!.riskBands" /></section>
        <section class="card">
          <header class="card-head"><h3>Recent activity</h3>@if (auth.can('SHIPPER_ADMIN', 'PLATFORM_ADMIN', 'SUPPORT')) { <a class="link" routerLink="/audit">Audit log</a> }</header>
          <ul class="feed">
            @for (a of data()!.recentActivity; track a.id) {
              <li><span class="feed-dot"></span><div><b>{{ a.action | label | lowercase }}</b><small>{{ a.actorEmail }} · {{ a.details }}</small></div><time>{{ a.createdAt | ago }}</time></li>
            }
          </ul>
        </section>
      </div>
    }
  `,
})
export class DashboardComponent implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  auth = inject(AuthService);
  user = this.auth.user;
  data = signal<Dashboard | null>(null);
  loading = signal(true);
  error = signal<string | null>(null);
  pct = pct;
  ago = ago;

  get firstName() { return (this.user()?.fullName ?? '').split(' ')[0]; }
  points = (): Point[] => (this.data()?.shipmentsOverTime ?? []).map((p) => ({ label: p.date, a: p.created, b: p.delayed }));

  ngOnInit() { this.load(); }
  load() {
    this.loading.set(true); this.error.set(null);
    this.api.dashboard().subscribe({ next: (d) => { this.data.set(d); this.loading.set(false); }, error: (e) => { this.error.set(errMsg(e)); this.loading.set(false); } });
  }
  seed() {
    this.api.seedDemo().subscribe({ next: () => { this.toast.show('Demo data added', 'success'); this.load(); }, error: (e) => this.toast.show(errMsg(e), 'error') });
  }
}
