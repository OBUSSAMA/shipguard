import { Component, OnInit, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { AgoPipe, EmptyComponent, PagerComponent, SkeletonComponent } from '../ui';
import { ApiService, errMsg } from '../core';
import { Notice, Paged } from '../models';

@Component({
  selector: 'sg-notifications',
  standalone: true,
  imports: [AgoPipe, EmptyComponent, PagerComponent, SkeletonComponent],
  template: `
    <div class="page-head">
      <div><h1>Notifications</h1><p>Shipment events and risk alerts for your role. E-mail delivery is simulated (logged on the server).</p></div>
      <div class="page-actions"><button class="btn" (click)="readAll()">Mark all as read</button></div>
    </div>
    <section class="card">
      <div class="tabs" role="tablist">
        <button role="tab" [class.on]="!unreadOnly" (click)="setUnread(false)">All</button>
        <button role="tab" [class.on]="unreadOnly" (click)="setUnread(true)">Unread</button>
      </div>
      @if (error()) { <sg-empty [danger]="true" title="Something went wrong" [text]="error()!"><button class="btn" (click)="load()">Try again</button></sg-empty> }
      @else if (!data()) { <sg-skeleton [rows]="5" /> }
      @else if (data()!.items.length === 0) { <sg-empty title="You're all caught up" text="New shipment events and risk alerts will show up here." /> }
      @else {
        <ul class="notes">
          @for (n of data()!.items; track n.id) {
            <li [class]="(n.read ? 'read ' : 'unread ') + n.severity.toLowerCase()">
              <button (click)="open(n)">
                <span class="note-icon">{{ n.severity === 'CRITICAL' ? '⛔' : n.severity === 'WARNING' ? '⚠' : 'ℹ' }}</span>
                <span class="note-body"><b>{{ n.title }}</b><small>{{ n.message }}</small></span>
                <time>{{ n.createdAt | ago }}</time>
                @if (!n.read) { <i class="unread-dot" aria-label="unread"></i> }
              </button>
            </li>
          }
        </ul>
        <sg-pager [page]="data()!.page" [totalPages]="data()!.totalPages" [total]="data()!.total" (changed)="goto($event)" />
      }
    </section>
  `,
})
export class NotificationsComponent implements OnInit {
  private api = inject(ApiService);
  private router = inject(Router);
  data = signal<Paged<Notice> | null>(null);
  error = signal<string | null>(null);
  unreadOnly = false; pageNo = 0;

  ngOnInit() { this.load(); }
  setUnread(v: boolean) { this.unreadOnly = v; this.pageNo = 0; this.load(); }
  goto(p: number) { this.pageNo = p; this.load(); }
  load() { this.error.set(null); this.api.notifications({ page: this.pageNo, size: 12, unreadOnly: this.unreadOnly }).subscribe({ next: (d) => this.data.set(d), error: (e) => this.error.set(errMsg(e)) }); }
  open(n: Notice) {
    const go = () => { if (n.link) this.router.navigateByUrl(n.link); };
    if (n.read) { go(); return; }
    this.api.markRead(n.id).subscribe({ next: () => { this.load(); go(); }, error: () => go() });
  }
  readAll() { this.api.readAll().subscribe(() => this.load()); }
}
