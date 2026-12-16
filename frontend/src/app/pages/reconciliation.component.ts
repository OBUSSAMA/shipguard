import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ApiService, AuthService, ToastService, errMsg } from '../core';
import { Invoice, Paged, ReconCounts, ReconRecord } from '../models';
import { EmptyComponent, ModalComponent, MoneyPipe, PagerComponent, SkeletonComponent, StatusComponent } from '../ui';

@Component({
  selector: 'sg-reconciliation',
  standalone: true,
  imports: [DatePipe, MoneyPipe, StatusComponent, SkeletonComponent, EmptyComponent, PagerComponent, ModalComponent],
  template: `
    <div class="page-head">
      <div><h1>Reconciliation</h1><p>Delivered shipments compared with what the carriers billed (simulated invoices).</p></div>
      <div class="page-actions">@if (auth.can('SHIPPER_ADMIN', 'SHIPPER_OPERATOR', 'PLATFORM_ADMIN')) { <button class="btn primary" (click)="run()" [disabled]="running">▶ {{ running ? 'Running...' : 'Run reconciliation' }}</button> }</div>
    </div>

    <div class="kpi-grid three">
      <div class="kpi success"><div><span>Matched</span><b>{{ counts()?.matched ?? '-' }}</b></div></div>
      <div class="kpi warning"><div><span>Unmatched</span><b>{{ counts()?.unmatched ?? '-' }}</b></div></div>
      <div class="kpi danger"><div><span>Discrepancies</span><b>{{ counts()?.discrepancy ?? '-' }}</b></div></div>
    </div>

    <section class="card">
      <header class="card-head"><h3>Recent carrier invoices</h3></header>
      @if (!invoices()) { <sg-skeleton [rows]="2" /> }
      @else if (invoices()!.items.length === 0) { <sg-empty title="No invoices yet" text="Deliver some shipments, then run reconciliation." /> }
      @else {
        <div class="settle-grid">
          @for (i of invoices()!.items; track i.id) {
            <div class="settle"><header><b class="mono">{{ i.number }}</b><small>{{ i.invoiceDate }}</small></header><div class="settle-net">{{ i.totalAmount | money: i.currency }}</div><small class="muted">{{ i.carrierName }} · {{ i.lineCount }} shipments</small></div>
          }
        </div>
      }
    </section>

    <section class="card">
      <header class="card-head"><h3>Matching results</h3></header>
      <div class="tabs" role="tablist">
        @for (t of tabs; track t[0]) { <button role="tab" [class.on]="status === t[0]" (click)="setStatus(t[0])">{{ t[1] }}</button> }
      </div>
      @if (error()) { <sg-empty [danger]="true" title="Something went wrong" [text]="error()!"><button class="btn" (click)="loadRecords()">Try again</button></sg-empty> }
      @else if (!records()) { <sg-skeleton [rows]="6" /> }
      @else if (records()!.items.length === 0) { <sg-empty title="Nothing here" text="No records for this filter yet." /> }
      @else {
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Shipment</th><th>Invoice</th><th class="right">Quoted</th><th class="right">Billed</th><th class="right">Difference</th><th>Status</th></tr></thead>
            <tbody>
              @for (r of records()!.items; track r.id) {
                <tr (click)="open = r" tabindex="0" (keydown.enter)="open = r">
                  <td><b class="mono">{{ r.shipmentReference }}</b><small>{{ r.route }}</small></td>
                  <td class="mono">{{ r.invoiceNumber || '-' }}</td>
                  <td class="right">{{ r.expectedAmount | money: r.currency }}</td>
                  <td class="right">{{ r.billedAmount === null ? '-' : (r.billedAmount | money: r.currency) }}</td>
                  <td class="right" [class.neg]="r.difference !== 0">{{ r.difference | money: r.currency }}</td>
                  <td><sg-status [value]="r.status" /></td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <sg-pager [page]="records()!.page" [totalPages]="records()!.totalPages" [total]="records()!.total" (changed)="goto($event)" />
      }
    </section>

    @if (open) {
      <sg-modal [title]="'Record ' + open.shipmentReference" (closed)="open = null">
        <dl class="facts">
          <div><dt>Status</dt><dd><sg-status [value]="open.status" /></dd></div>
          <div><dt>Carrier</dt><dd>{{ open.carrierName }}</dd></div>
          <div><dt>Quoted price</dt><dd>{{ open.expectedAmount | money: open.currency }}</dd></div>
          <div><dt>Billed</dt><dd>{{ open.billedAmount === null ? '-' : (open.billedAmount | money: open.currency) }}</dd></div>
          <div><dt>Difference</dt><dd>{{ open.difference | money: open.currency }}</dd></div>
          <div><dt>Invoice</dt><dd class="mono">{{ open.invoiceNumber || 'none' }}</dd></div>
          <div><dt>Route</dt><dd>{{ open.route }}</dd></div>
          <div><dt>Reconciled</dt><dd>{{ open.createdAt | date: 'MMM d, HH:mm' }}</dd></div>
        </dl>
        @if (open.note) { <div class="alert warn">{{ open.note }}</div> }
      </sg-modal>
    }
  `,
})
export class ReconciliationComponent implements OnInit {
  private api = inject(ApiService);
  private toast = inject(ToastService);
  auth = inject(AuthService);

  counts = signal<ReconCounts | null>(null);
  invoices = signal<Paged<Invoice> | null>(null);
  records = signal<Paged<ReconRecord> | null>(null);
  error = signal<string | null>(null);
  status = ''; pageNo = 0; running = false; open: ReconRecord | null = null;
  tabs: [string, string][] = [['', 'All'], ['MATCHED', 'Matched'], ['UNMATCHED', 'Unmatched'], ['DISCREPANCY', 'Discrepancies']];

  ngOnInit() { this.refresh(); }
  refresh() {
    this.api.reconCounts().subscribe((c) => this.counts.set(c));
    this.api.invoices({ size: 6 }).subscribe((i) => this.invoices.set(i));
    this.loadRecords();
  }
  setStatus(s: string) { this.status = s; this.pageNo = 0; this.loadRecords(); }
  goto(p: number) { this.pageNo = p; this.loadRecords(); }
  loadRecords() {
    this.error.set(null);
    this.api.recon({ page: this.pageNo, size: 10, status: this.status }).subscribe({ next: (r) => this.records.set(r), error: (e) => this.error.set(errMsg(e)) });
  }
  run() {
    this.running = true;
    this.api.runRecon().subscribe({
      next: (r) => { this.running = false; this.toast.show(`${r.invoicesCreated} invoice(s): ${r.matched} matched, ${r.discrepancies} discrepancies, ${r.unmatched} unmatched`, r.discrepancies + r.unmatched ? 'warning' : 'success', 'Reconciliation finished'); this.refresh(); },
      error: (e) => { this.running = false; this.toast.show(errMsg(e), 'error'); },
    });
  }
}
