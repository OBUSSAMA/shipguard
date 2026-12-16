import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, errMsg } from '../core';
import { Audit, Paged } from '../models';
import { EmptyComponent, PagerComponent, RoleBadgeComponent, SkeletonComponent } from '../ui';

@Component({
  selector: 'sg-audit',
  standalone: true,
  imports: [FormsModule, DatePipe, EmptyComponent, PagerComponent, RoleBadgeComponent, SkeletonComponent],
  template: `
    <div class="page-head"><div><h1>Audit log</h1><p>Who did what, when and from where. Entries cannot be edited.</p></div></div>
    <section class="card">
      <div class="filters"><label class="search"><input placeholder="Search by user, action or details" [(ngModel)]="q" (ngModelChange)="changed()" name="q" /></label></div>
      @if (error()) { <sg-empty [danger]="true" title="Something went wrong" [text]="error()!"><button class="btn" (click)="load()">Try again</button></sg-empty> }
      @else if (!data()) { <sg-skeleton [rows]="8" /> }
      @else if (data()!.items.length === 0) { <sg-empty title="No entries" /> }
      @else {
        <div class="table-wrap">
          <table class="table static">
            <thead><tr><th>When</th><th>Who</th><th>Action</th><th>Details</th><th>IP</th></tr></thead>
            <tbody>
              @for (a of data()!.items; track a.id) {
                <tr>
                  <td class="muted nowrap">{{ a.createdAt | date: 'MMM d, HH:mm:ss' }}</td>
                  <td><b>{{ a.actorEmail }}</b><small><sg-role [role]="a.actorRole ?? ''" /></small></td>
                  <td><span class="action">{{ a.action }}</span></td>
                  <td class="details">{{ a.details || '-' }}<small class="mono">{{ (a.correlationId ?? '').slice(0, 8) }}</small></td>
                  <td class="mono muted">{{ a.ip || '-' }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <sg-pager [page]="data()!.page" [totalPages]="data()!.totalPages" [total]="data()!.total" (changed)="goto($event)" />
      }
    </section>
  `,
})
export class AuditComponent implements OnInit {
  private api = inject(ApiService);
  data = signal<Paged<Audit> | null>(null);
  error = signal<string | null>(null);
  q = ''; pageNo = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit() { this.load(); }
  changed() { clearTimeout(this.timer); this.timer = setTimeout(() => { this.pageNo = 0; this.load(); }, 300); }
  goto(p: number) { this.pageNo = p; this.load(); }
  load() { this.error.set(null); this.api.audit({ page: this.pageNo, size: 15, q: this.q }).subscribe({ next: (d) => this.data.set(d), error: (e) => this.error.set(errMsg(e)) }); }
}
