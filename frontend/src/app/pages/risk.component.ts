import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiService, AuthService, ToastService, errMsg } from '../core';
import { Assessment, Paged, ScoreResponse } from '../models';
import { EmptyComponent, GaugeComponent, ModalComponent, MoneyPipe, PagerComponent, SkeletonComponent, StatusComponent } from '../ui';

@Component({
  selector: 'sg-risk',
  standalone: true,
  imports: [FormsModule, RouterLink, DatePipe, DecimalPipe, MoneyPipe, GaugeComponent, ModalComponent, EmptyComponent, SkeletonComponent, PagerComponent, StatusComponent],
  template: `
    <div class="page-head"><div><h1>Risk review</h1><p>Shipments the model was not sure about wait here for a human decision.</p></div></div>

    <div class="grid-main-side">
      <div>
        <div class="tabs" role="tablist">
          <button role="tab" [class.on]="tab === 'PENDING'" (click)="setTab('PENDING')">Pending @if (pendingCount() !== null) { <em>{{ pendingCount() }}</em> }</button>
          <button role="tab" [class.on]="tab === 'DECIDED'" (click)="setTab('DECIDED')">Decided</button>
        </div>

        @if (error()) {
          <sg-empty [danger]="true" title="Something went wrong" [text]="error()!"><button class="btn" (click)="load()">Try again</button></sg-empty>
        } @else if (loading() && !data()) {
          <sg-skeleton [rows]="4" [height]="130" />
        } @else if (data()!.items.length === 0) {
          <section class="card"><sg-empty [title]="tab === 'PENDING' ? 'Queue is clear' : 'No decisions yet'" [text]="tab === 'PENDING' ? 'No shipment is waiting for review. Book a medium-risk shipment (long route, heavy, high value) to send one here.' : 'Reviewed cases appear here with the reviewer identity.'" /></section>
        } @else {
          <div class="cases">
            @for (a of data()!.items; track a.id) {
              <article class="case" [class]="'case ' + a.band.toLowerCase()">
                <sg-gauge [score]="a.score" [size]="130" />
                <div class="case-body">
                  <header><a class="case-link" [routerLink]="['/risk', a.id]"><b class="mono">{{ a.shipmentReference }}</b></a><sg-status [value]="a.shipmentStatus" /></header>
                  <div class="case-amount">{{ a.route }} <small>· {{ a.carrierName }}</small></div>
                  <small>{{ a.weightKg | number: '1.0-0' }} kg · declared {{ a.declaredValue | money: a.currency }}</small>
                  <ul class="reasons">@for (f of a.factors; track f.name) { <li><b>{{ f.name }}</b> · {{ f.detail }}</li> }</ul>
                  @if (a.reviewStatus === 'PENDING') {
                    @if (auth.can('RISK_REVIEWER', 'SHIPPER_ADMIN', 'PLATFORM_ADMIN')) {
                      <div class="case-actions"><button class="btn success" (click)="deciding = { id: a.id, choice: 'APPROVE', ref: a.shipmentReference }">Approve & book</button><button class="btn danger" (click)="deciding = { id: a.id, choice: 'HOLD', ref: a.shipmentReference }">Hold</button></div>
                    } @else { <small class="muted">Your role can view but not decide.</small> }
                  } @else {
                    <div class="decided"><sg-status [value]="a.reviewStatus" /><small>by <b>{{ a.reviewedByName }}</b> · {{ a.reviewedAt | date: 'MMM d, HH:mm' }}@if (a.reviewNote) { · "{{ a.reviewNote }}" }</small></div>
                  }
                </div>
              </article>
            }
            <sg-pager [page]="data()!.page" [totalPages]="data()!.totalPages" [total]="data()!.total" (changed)="goto($event)" />
          </div>
        }
      </div>

      <section class="card">
        <header class="card-head"><h3>Try the risk model</h3></header>
        <div class="form compact">
          <label>Distance: {{ w.distanceKm }} km<input type="range" min="50" max="9000" step="50" [(ngModel)]="w.distanceKm" name="wd" /></label>
          <label>Weight: {{ w.weightKg }} kg<input type="range" min="1" max="1500" step="1" [(ngModel)]="w.weightKg" name="ww" /></label>
          <label>Declared value: {{ w.declaredValue | number }}<input type="range" min="0" max="200000" step="500" [(ngModel)]="w.declaredValue" name="wv" /></label>
          <label>Carrier reliability: {{ w.carrierReliability }}<input type="range" min="0.5" max="1" step="0.01" [(ngModel)]="w.carrierReliability" name="wr" /></label>
          <label>Hour (UTC): {{ w.hourUtc }}<input type="range" min="0" max="23" [(ngModel)]="w.hourUtc" name="wh" /></label>
          <label class="check"><input type="checkbox" [(ngModel)]="w.weatherRisk" name="wx" /> Adverse weather on the lane</label>
          <button class="btn" (click)="score()">Score it</button>
          @if (res()) {
            <div class="whatif-res">
              <sg-gauge [score]="res()!.score" [size]="170" />
              <sg-status [value]="res()!.band" />
              <ul class="reasons">@for (f of res()!.factors; track f.name) { <li><b>{{ f.name }}</b> · {{ f.detail }}</li> }</ul>
              <small class="muted">Model {{ res()!.modelVersion }} @if (res()!.cacheHit) { · served from Redis cache }</small>
            </div>
          }
        </div>
      </section>
    </div>

    @if (deciding) {
      <sg-modal [title]="(deciding.choice === 'APPROVE' ? 'Approve ' : 'Hold ') + deciding.ref" (closed)="deciding = null">
        <div class="form">
          <p class="muted">{{ deciding.choice === 'APPROVE' ? 'The shipment will be booked with its carrier.' : 'The shipment will be placed on hold and the team alerted.' }} Your name is stored with the decision.</p>
          <label>Note (optional)<textarea rows="3" [(ngModel)]="note" name="note" maxlength="300" placeholder="Why this decision?"></textarea></label>
          @if (decideError) { <div class="form-error">{{ decideError }}</div> }
          <button class="btn block" [class]="'btn block ' + (deciding.choice === 'APPROVE' ? 'success' : 'danger')" [disabled]="busy" (click)="confirm()">{{ busy ? 'Saving...' : deciding.choice === 'APPROVE' ? 'Confirm approval' : 'Confirm hold' }}</button>
        </div>
      </sg-modal>
    }
  `,
})
export class RiskComponent implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  auth = inject(AuthService);

  tab: 'PENDING' | 'DECIDED' = 'PENDING';
  pageNo = 0;
  data = signal<Paged<Assessment> | null>(null);
  pendingCount = signal<number | null>(null);
  loading = signal(true);
  error = signal<string | null>(null);
  deciding: { id: string; choice: 'APPROVE' | 'HOLD'; ref: string } | null = null;
  note = ''; busy = false; decideError = '';

  w = { distanceKm: 1800, weightKg: 120, declaredValue: 6000, carrierReliability: 0.85, hourUtc: 14, weatherRisk: true };
  res = signal<ScoreResponse | null>(null);

  ngOnInit() { this.load(); }
  setTab(t: 'PENDING' | 'DECIDED') { this.tab = t; this.pageNo = 0; this.load(); }
  goto(p: number) { this.pageNo = p; this.load(); }

  load() {
    this.loading.set(true); this.error.set(null);
    this.api.assessments({ page: this.pageNo, size: 6, reviewStatus: this.tab }).subscribe({
      next: (p) => { this.data.set(p); this.loading.set(false); if (this.tab === 'PENDING') this.pendingCount.set(p.total); },
      error: (e) => { this.error.set(errMsg(e)); this.loading.set(false); },
    });
    if (this.tab !== 'PENDING') this.api.assessments({ size: 1, reviewStatus: 'PENDING' }).subscribe((p) => this.pendingCount.set(p.total));
  }

  confirm() {
    if (!this.deciding) return;
    this.busy = true; this.decideError = '';
    this.api.decide(this.deciding.id, this.deciding.choice, this.note).subscribe({
      next: () => { this.busy = false; this.deciding = null; this.note = ''; this.toast.show('Decision recorded and added to the audit trail', 'success'); this.load(); },
      error: (e) => { this.busy = false; this.decideError = errMsg(e); },
    });
  }

  score() {
    this.api.score({ distanceKm: +this.w.distanceKm, weightKg: +this.w.weightKg, declaredValue: +this.w.declaredValue, carrierReliability: +this.w.carrierReliability, hourUtc: +this.w.hourUtc, weatherRisk: this.w.weatherRisk })
      .subscribe({ next: (r) => this.res.set(r), error: (e) => this.toast.show(errMsg(e), 'error') });
  }
}
