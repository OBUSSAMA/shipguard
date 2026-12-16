// Small design system: logo, badges, gauge, charts, modal, drawer, pager and pipes. All standalone.
import { Component, EventEmitter, HostListener, Input, Output, Pipe, PipeTransform, inject } from '@angular/core';
import { ToastService, ago, initials, label, money, roleLabel } from './core';

// ---------------------------------------------------------------- pipes
@Pipe({ name: 'money', standalone: true }) export class MoneyPipe implements PipeTransform { transform(v: number | null | undefined, cur = 'EUR') { return money(v, cur); } }
@Pipe({ name: 'ago', standalone: true }) export class AgoPipe implements PipeTransform { transform(v: string) { return ago(v); } }
@Pipe({ name: 'label', standalone: true }) export class LabelPipe implements PipeTransform { transform(v: string | null | undefined) { return label(v ?? ''); } }
@Pipe({ name: 'role', standalone: true }) export class RolePipe implements PipeTransform { transform(v: string | null | undefined) { return roleLabel(v ?? ''); } }

// ---------------------------------------------------------------- brand
@Component({
  selector: 'sg-logo',
  standalone: true,
  template: `
    <span class="wordmark" [style.font-size.px]="size">
      <svg [attr.width]="size + 8" [attr.height]="size + 8" viewBox="0 0 64 64" aria-hidden="true">
        <defs><linearGradient id="sgLogo" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#0e7490" /><stop offset="1" stop-color="#14b8a6" /></linearGradient></defs>
        <path d="M32 4 56 13v18c0 15-10 26-24 30C18 57 8 46 8 31V13z" fill="url(#sgLogo)" />
        <rect x="19" y="26" width="26" height="16" rx="3" fill="#fff" />
        <path d="M19 32h26M26 26v16M33 26v16" stroke="#0e7490" stroke-width="2" />
        <path d="M14 50c10-6 26-6 36 0" fill="none" stroke="#fff" stroke-width="2.5" stroke-linecap="round" stroke-dasharray="1 5" />
      </svg>
      <span>Ship<b>Guard</b></span>
    </span>
  `,
})
export class LogoComponent { @Input() size = 22; }

// ---------------------------------------------------------------- badges
const TONES: Record<string, string> = {
  BOOKED: 'info', PICKED_UP: 'info', IN_TRANSIT: 'info', DELIVERED: 'success', DELAYED: 'warning', HELD: 'danger', CANCELLED: 'neutral', RETURNED: 'violet', CREATED: 'neutral',
  MATCHED: 'success', UNMATCHED: 'warning', DISCREPANCY: 'danger', APPROVED: 'success', PENDING: 'warning', NOT_REQUIRED: 'neutral',
  AUTO_ROUTE: 'success', REVIEW: 'warning', HOLD: 'danger',
};

@Component({ selector: 'sg-badge', standalone: true, template: `<span class="badge" [class]="'badge ' + tone"><ng-content /></span>` })
export class BadgeComponent { @Input() tone = 'neutral'; }

@Component({
  selector: 'sg-status',
  standalone: true,
  imports: [LabelPipe],
  template: `@if (value) { <span class="badge" [class]="'badge ' + tone"><i></i>{{ value | label }}</span> } @else { <span class="muted">-</span> }`,
})
export class StatusComponent { @Input() value: string | null | undefined = ''; get tone() { return TONES[this.value ?? ''] ?? 'neutral'; } }

@Component({
  selector: 'sg-risk',
  standalone: true,
  template: `@if (score !== null && score !== undefined) { <span class="risk" [class]="'risk ' + tone">{{ score.toFixed(2) }}</span> } @else { <span class="muted">-</span> }`,
})
export class RiskChipComponent { @Input() score: number | null | undefined; get tone() { const s = this.score ?? 0; return s < 0.3 ? 'success' : s < 0.7 ? 'warning' : 'danger'; } }

@Component({ selector: 'sg-env', standalone: true, template: `<span class="env" [class]="'env ' + (env === 'PRODUCTION' ? 'prod' : 'sandbox')">{{ env }}</span>` })
export class EnvBadgeComponent { @Input() env = 'SANDBOX'; }

@Component({ selector: 'sg-role', standalone: true, imports: [RolePipe], template: `<span class="role-badge">{{ role | role }}</span>` })
export class RoleBadgeComponent { @Input() role = ''; }

@Component({ selector: 'sg-avatar', standalone: true, template: `<span class="avatar" [style.width.px]="size" [style.height.px]="size" [style.font-size.px]="size * 0.38">{{ text }}</span>` })
export class AvatarComponent { @Input() name = ''; @Input() size = 36; get text() { return initials(this.name); } }

@Component({
  selector: 'sg-id',
  standalone: true,
  template: `@if (value) { <button class="idchip" title="Click to copy" (click)="copy()">{{ short }}</button> } @else { <span class="muted">-</span> }`,
})
export class IdChipComponent {
  @Input() value: string | null | undefined;
  private toast = inject(ToastService);
  get short() { const v = this.value ?? ''; return v.length > 22 ? v.slice(0, 10) + '…' + v.slice(-6) : v; }
  copy() { navigator.clipboard?.writeText(this.value ?? ''); this.toast.show('Copied to clipboard', 'success'); }
}

// ---------------------------------------------------------------- feedback
@Component({
  selector: 'sg-skeleton',
  standalone: true,
  template: `<div class="skeleton-rows">@for (r of rowsArray; track $index) { <div class="skeleton" [style.height.px]="height" [style.border-radius.px]="8"></div> }</div>`,
})
export class SkeletonComponent { @Input() rows = 4; @Input() height = 46; get rowsArray() { return Array.from({ length: this.rows }); } }

@Component({
  selector: 'sg-empty',
  standalone: true,
  template: `<div class="empty"><div class="empty-art" [class.danger]="danger">{{ danger ? '!' : '✦' }}</div><h4>{{ title }}</h4>@if (text) { <p>{{ text }}</p> }<ng-content /></div>`,
})
export class EmptyComponent { @Input() title = ''; @Input() text = ''; @Input() danger = false; }

@Component({
  selector: 'sg-pager',
  standalone: true,
  template: `
    <div class="pager">
      <span>{{ total }} result{{ total === 1 ? '' : 's' }}@if (totalPages > 1) { · page {{ page + 1 }} of {{ totalPages }} }</span>
      @if (totalPages > 1) {
        <div>
          <button class="icon-btn" [disabled]="page === 0" (click)="changed.emit(page - 1)" aria-label="Previous page">‹</button>
          <button class="icon-btn" [disabled]="page + 1 >= totalPages" (click)="changed.emit(page + 1)" aria-label="Next page">›</button>
        </div>
      }
    </div>
  `,
})
export class PagerComponent { @Input() page = 0; @Input() totalPages = 0; @Input() total = 0; @Output() changed = new EventEmitter<number>(); }

// ---------------------------------------------------------------- overlays
@Component({
  selector: 'sg-modal',
  standalone: true,
  template: `
    <div class="overlay" (mousedown)="$event.target === $event.currentTarget && closed.emit()">
      <div class="modal" [style.max-width.px]="width" role="dialog" aria-modal="true" [attr.aria-label]="title">
        <header><h3>{{ title }}</h3><button class="icon-btn" (click)="closed.emit()" aria-label="Close">×</button></header>
        <div class="modal-body"><ng-content /></div>
      </div>
    </div>
  `,
})
export class ModalComponent {
  @Input() title = ''; @Input() width = 520; @Output() closed = new EventEmitter<void>();
  @HostListener('document:keydown.escape') esc() { this.closed.emit(); }
}

@Component({
  selector: 'sg-drawer',
  standalone: true,
  template: `
    <div class="overlay drawer-overlay" (mousedown)="$event.target === $event.currentTarget && closed.emit()">
      <aside class="drawer" role="dialog" aria-modal="true" [attr.aria-label]="title">
        <header><div><h3>{{ title }}</h3>@if (subtitle) { <p>{{ subtitle }}</p> }</div><button class="icon-btn" (click)="closed.emit()" aria-label="Close">×</button></header>
        <div class="drawer-body"><ng-content /></div>
      </aside>
    </div>
  `,
})
export class DrawerComponent {
  @Input() title = ''; @Input() subtitle = ''; @Output() closed = new EventEmitter<void>();
  @HostListener('document:keydown.escape') esc() { this.closed.emit(); }
}

// ---------------------------------------------------------------- risk gauge (0..1, three colour bands)
@Component({
  selector: 'sg-gauge',
  standalone: true,
  template: `
    <svg viewBox="0 0 200 124" [attr.width]="size" role="img" [attr.aria-label]="'Risk score ' + score.toFixed(2) + ' out of 1'">
      <path [attr.d]="arc(0, 0.3)" stroke="var(--success)" stroke-width="16" fill="none" />
      <path [attr.d]="arc(0.3, 0.7)" stroke="var(--warning)" stroke-width="16" fill="none" />
      <path [attr.d]="arc(0.7, 1)" stroke="var(--danger)" stroke-width="16" fill="none" />
      <line x1="100" y1="100" [attr.x2]="needle[0]" [attr.y2]="needle[1]" stroke="var(--text)" stroke-width="4" stroke-linecap="round" />
      <circle cx="100" cy="100" r="7" fill="var(--text)" />
      <text x="100" y="110" text-anchor="middle" font-size="26" font-weight="700" [attr.fill]="color">{{ score.toFixed(2) }}</text>
    </svg>
  `,
})
export class GaugeComponent {
  @Input() score = 0; @Input() size = 220;
  private pt(v: number, r = 80): [number, number] { const a = Math.PI * (1 - v); return [100 + r * Math.cos(a), 100 - r * Math.sin(a)]; }
  arc(a: number, b: number) { const [x1, y1] = this.pt(a), [x2, y2] = this.pt(b); return `M ${x1} ${y1} A 80 80 0 0 1 ${x2} ${y2}`; }
  get needle() { return this.pt(Math.min(Math.max(this.score, 0), 1), 64); }
  get color() { return this.score < 0.3 ? 'var(--success)' : this.score < 0.7 ? 'var(--warning)' : 'var(--danger)'; }
}

// ---------------------------------------------------------------- charts (plain SVG, no library)
export interface Point { label: string; a: number; b?: number; }

@Component({
  selector: 'sg-area',
  standalone: true,
  template: `
    <svg viewBox="0 0 600 240" class="chart-svg" role="img" aria-label="Shipments over time">
      @for (g of grid; track g.y) { <line x1="34" [attr.x2]="590" [attr.y1]="g.y" [attr.y2]="g.y" stroke="var(--line)" stroke-dasharray="3 3" /><text x="28" [attr.y]="g.y + 4" text-anchor="end" font-size="11" fill="var(--muted)">{{ g.v }}</text> }
      <path [attr.d]="area" fill="url(#sgArea)" />
      <defs><linearGradient id="sgArea" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#0e7490" stop-opacity="0.35" /><stop offset="1" stop-color="#0e7490" stop-opacity="0" /></linearGradient></defs>
      <polyline [attr.points]="line('a')" fill="none" stroke="#0e7490" stroke-width="2.5" stroke-linejoin="round" />
      <polyline [attr.points]="line('b')" fill="none" stroke="#f59e0b" stroke-width="2" stroke-dasharray="5 4" stroke-linejoin="round" />
      @for (p of data; track p.label; let i = $index) {
        <circle [attr.cx]="x(i)" [attr.cy]="y(p.a)" r="3" fill="#0e7490"><title>{{ p.label }}: {{ p.a }} created{{ p.b !== undefined ? ', ' + p.b + ' delayed' : '' }}</title></circle>
        @if (i % 2 === 0) { <text [attr.x]="x(i)" y="232" text-anchor="middle" font-size="11" fill="var(--muted)">{{ p.label.slice(5) }}</text> }
      }
    </svg>
    <div class="legend"><span><i style="background:#0e7490"></i>Created</span><span><i style="background:#f59e0b"></i>Delayed</span></div>
  `,
})
export class AreaChartComponent {
  @Input() data: Point[] = [];
  get max() { return Math.max(4, ...this.data.map((d) => Math.max(d.a, d.b ?? 0))); }
  x(i: number) { return 40 + (i * 540) / Math.max(this.data.length - 1, 1); }
  y(v: number) { return 200 - (v / this.max) * 180; }
  line(k: 'a' | 'b') { return this.data.map((d, i) => `${this.x(i)},${this.y(k === 'a' ? d.a : d.b ?? 0)}`).join(' '); }
  get area() { return this.data.length ? `M ${this.x(0)} 200 ` + this.data.map((d, i) => `L ${this.x(i)} ${this.y(d.a)}`).join(' ') + ` L ${this.x(this.data.length - 1)} 200 Z` : ''; }
  get grid() { return [0, 0.5, 1].map((f) => ({ y: 200 - f * 180, v: Math.round(this.max * f) })); }
}

export interface Slice { name: string; count: number; }

@Component({
  selector: 'sg-donut',
  standalone: true,
  imports: [],
  template: `
    <div class="donut">
      <svg viewBox="0 0 42 42" width="170" height="170" role="img" aria-label="Distribution">
        <circle cx="21" cy="21" r="15.915" fill="none" stroke="var(--line)" stroke-width="5" />
        @for (a of arcs; track a.name) { <circle cx="21" cy="21" r="15.915" fill="none" [attr.stroke]="a.color" stroke-width="5" [attr.stroke-dasharray]="a.dash" [attr.stroke-dashoffset]="a.offset" transform="rotate(-90 21 21)"><title>{{ a.name }}: {{ a.count }}</title></circle> }
        <text x="21" y="23" text-anchor="middle" font-size="8" font-weight="700" fill="var(--text)">{{ total }}</text>
      </svg>
      <ul class="legend vertical">@for (a of arcs; track a.name) { <li><i [style.background]="a.color"></i>{{ a.name.replace('_', ' ') }}<b>{{ a.count }}</b></li> }</ul>
    </div>
  `,
})
export class DonutComponent {
  @Input() data: Slice[] = [];
  @Input() colors: Record<string, string> = { AUTO_ROUTE: '#16a34a', REVIEW: '#f59e0b', HOLD: '#dc2626' };
  get total() { return this.data.reduce((s, d) => s + d.count, 0); }
  get arcs() {
    let acc = 0;
    return this.data.map((d) => {
      const pct = this.total ? (d.count / this.total) * 100 : 0;
      const arc = { name: d.name, count: d.count, color: this.colors[d.name] ?? '#64748b', dash: `${pct} ${100 - pct}`, offset: -acc };
      acc += pct;
      return arc;
    });
  }
}

@Component({
  selector: 'sg-bars',
  standalone: true,
  template: `
    <svg viewBox="0 0 600 220" class="chart-svg" role="img" aria-label="Risk score distribution">
      @for (d of data; track d.name; let i = $index) {
        <rect [attr.x]="50 + i * 110" [attr.y]="180 - h(d.count)" width="70" [attr.height]="h(d.count)" rx="6" [attr.fill]="colors[i] ?? '#64748b'"><title>{{ d.name }}: {{ d.count }}</title></rect>
        <text [attr.x]="85 + i * 110" [attr.y]="172 - h(d.count)" text-anchor="middle" font-size="12" font-weight="600" fill="var(--text)">{{ d.count }}</text>
        <text [attr.x]="85 + i * 110" y="204" text-anchor="middle" font-size="12" fill="var(--muted)">{{ d.name }}</text>
      }
    </svg>
  `,
})
export class BarsComponent {
  @Input() data: Slice[] = [];
  colors = ['#16a34a', '#84cc16', '#f59e0b', '#f97316', '#dc2626'];
  get max() { return Math.max(1, ...this.data.map((d) => d.count)); }
  h(v: number) { return (v / this.max) * 140; }
}
