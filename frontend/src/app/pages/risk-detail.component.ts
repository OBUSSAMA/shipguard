import { DatePipe, DecimalPipe, LowerCasePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService, errMsg } from '../core';
import { Assessment, ModelInfo } from '../models';
import { EmptyComponent, GaugeComponent, LabelPipe, MoneyPipe, SkeletonComponent, StatusComponent } from '../ui';

@Component({
  selector: 'sg-risk-detail',
  standalone: true,
  imports: [RouterLink, DatePipe, DecimalPipe, LowerCasePipe, MoneyPipe, LabelPipe, GaugeComponent, SkeletonComponent, StatusComponent, EmptyComponent],
  template: `
    <a routerLink="/risk" class="back">← Risk review</a>
    @if (error()) { <sg-empty [danger]="true" title="Something went wrong" [text]="error()!" /> }
    @else if (!a()) { <sg-skeleton [rows]="6" /> }
    @else {
      <div class="page-head"><div><h1>Assessment · {{ a()!.shipmentReference }}</h1><p>{{ a()!.route }} · {{ a()!.carrierName }} · declared {{ a()!.declaredValue | money: a()!.currency }}</p></div><sg-status [value]="a()!.shipmentStatus" /></div>

      <div class="grid-2">
        <section class="card">
          <header class="card-head"><h3>Risk score</h3></header>
          <div class="gauge-box">
            <sg-gauge [score]="a()!.score" [size]="280" />
            <sg-status [value]="a()!.band" />
            <small class="muted">Model {{ a()!.modelVersion }} @if (a()!.cacheHit) { · score served from Redis cache }</small>
            <div class="band-legend"><span class="ok">0.00-0.29 AUTO-ROUTE</span><span class="warn">0.30-0.69 REVIEW</span><span class="bad">0.70-1.00 HOLD</span></div>
          </div>
        </section>

        <section class="card">
          <header class="card-head"><h3>Top contributing factors</h3></header>
          <ul class="reasons big">@for (f of a()!.factors; track f.name) { <li><b>{{ f.name }}</b> · {{ f.detail }}<small>impact +{{ f.impact }} (log-odds)</small></li> }</ul>
          <h4 class="section-title">Features the model saw</h4>
          <dl class="facts">
            <div><dt>Distance</dt><dd>{{ a()!.features['distanceKm'] | number: '1.0-0' }} km</dd></div>
            <div><dt>Weight</dt><dd>{{ a()!.features['weightKg'] }} kg</dd></div>
            <div><dt>Carrier reliability</dt><dd>{{ a()!.features['carrierReliability'] }}</dd></div>
            <div><dt>Hour (UTC)</dt><dd>{{ a()!.features['hourUtc'] }}:00</dd></div>
            <div><dt>Declared value</dt><dd>{{ a()!.features['declaredValue'] | number: '1.0-0' }}</dd></div>
            <div><dt>Weather risk</dt><dd>{{ a()!.features['weatherRisk'] ? 'yes (synthetic)' : 'no' }}</dd></div>
          </dl>
          <p class="hint">Only non-personal signals are scored and cached: no names, no addresses.</p>
          @if (model()) { <p class="hint"><b>Model:</b> {{ model()!.algorithm }}. {{ model()!.trainingNote }}</p> }
        </section>
      </div>

      <div class="grid-2">
        <section class="card">
          <header class="card-head"><h3>Review decision</h3></header>
          @if (a()!.reviewStatus === 'NOT_REQUIRED') { <p class="muted">No manual review was needed for this score.</p> }
          @if (a()!.reviewStatus === 'PENDING') { <p class="muted">Waiting in the review queue. <a class="link" routerLink="/risk">Go to the queue</a></p> }
          @if (a()!.reviewStatus === 'APPROVED' || a()!.reviewStatus === 'HELD') {
            <div class="decided big"><sg-status [value]="a()!.reviewStatus" /><p>Decided by <b>{{ a()!.reviewedByName }}</b> on {{ a()!.reviewedAt | date: 'MMM d, y HH:mm' }}</p>@if (a()!.reviewNote) { <blockquote>{{ a()!.reviewNote }}</blockquote> }</div>
          }
          <h4 class="section-title">Audit history</h4>
          @if ((a()!.reviewHistory ?? []).length === 0) { <p class="muted">No audit entries yet.</p> }
          <ul class="feed">@for (h of a()!.reviewHistory ?? []; track h.id) { <li><span class="feed-dot"></span><div><b>{{ h.action | label | lowercase }}</b><small>{{ h.actorEmail }} ({{ h.actorRole }}) · {{ h.createdAt | date: 'MMM d, HH:mm' }}</small></div></li> }</ul>
        </section>

        <section class="card">
          <header class="card-head"><h3>Shipment timeline</h3><a class="link" routerLink="/shipments">All shipments</a></header>
          <ol class="timeline">@for (e of a()!.timeline ?? []; track $index) { <li><i></i><div><b>{{ e.type | label | lowercase }}</b><span>{{ e.message }}</span><small>{{ e.actor }} · {{ e.createdAt | date: 'MMM d, HH:mm' }}</small></div></li> }</ol>
        </section>
      </div>
    }
  `,
})
export class RiskDetailComponent implements OnInit {
  private api = inject(ApiService);
  private route = inject(ActivatedRoute);
  a = signal<Assessment | null>(null);
  model = signal<ModelInfo | null>(null);
  error = signal<string | null>(null);

  ngOnInit() {
    this.api.assessment(this.route.snapshot.paramMap.get('id')!).subscribe({ next: (a) => this.a.set(a), error: (e) => this.error.set(errMsg(e)) });
    this.api.model().subscribe((m) => this.model.set(m));
  }
}
