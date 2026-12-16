// App shell: header (brand, tenant identity, environment, notifications, user menu) + sidebar navigation.
import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ApiService, AuthService, ToastService } from './core';
import { AvatarComponent, EnvBadgeComponent, LogoComponent, RoleBadgeComponent } from './ui';
import { Role } from './models';

interface NavItem { path: string; label: string; icon: string; roles?: Role[]; }

@Component({
  selector: 'sg-shell',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, LogoComponent, EnvBadgeComponent, RoleBadgeComponent, AvatarComponent],
  template: `
    <div class="shell">
      <header class="topbar">
        <a routerLink="/dashboard" class="brand" aria-label="ShipGuard home"><sg-logo [size]="20" /></a>

        <div class="identity" aria-label="Tenant identity">
          <div class="merchant"><b>{{ user()?.tenantName }}</b><code>{{ user()?.tenantShortId }}</code></div>
          <sg-env [env]="user()?.environment ?? 'SANDBOX'" />
        </div>

        <div class="top-actions">
          <button class="icon-btn" (click)="toggleTheme()" aria-label="Toggle dark mode">{{ dark ? '☀' : '☾' }}</button>
          <button class="icon-btn bell" (click)="go('/notifications')" [attr.aria-label]="'Notifications, ' + unread() + ' unread'">
            🔔 @if (unread() > 0) { <span class="dot">{{ unread() > 9 ? '9+' : unread() }}</span> }
          </button>
          <div class="usermenu">
            <button class="user-btn" (click)="menu = !menu" [attr.aria-expanded]="menu">
              <sg-avatar [name]="user()?.fullName ?? ''" />
              <span class="user-text"><b>{{ user()?.fullName }}</b><sg-role [role]="user()?.role ?? ''" /></span>
            </button>
            @if (menu) {
              <div class="menu" (mouseleave)="menu = false">
                <div class="menu-head"><b>{{ user()?.fullName }}</b><span>{{ user()?.email }}</span></div>
                <button (click)="menu = false; go('/settings')">Account settings</button>
                <button (click)="logout()">Sign out</button>
              </div>
            }
          </div>
        </div>
      </header>

      <nav class="sidebar" aria-label="Main">
        @for (n of visibleNav(); track n.path) {
          <a [routerLink]="n.path" routerLinkActive="on"><span class="ico">{{ n.icon }}</span><span>{{ n.label }}</span>
            @if (n.path === '/notifications' && unread() > 0) { <em>{{ unread() }}</em> }
          </a>
        }
        <div class="side-foot"><small>ShipGuard · logistics simulation</small></div>
      </nav>

      <main class="content"><router-outlet /></main>
    </div>
  `,
})
export class ShellComponent implements OnInit, OnDestroy {
  private auth = inject(AuthService);
  private api = inject(ApiService);
  private toast = inject(ToastService);
  private router = inject(Router);

  user = this.auth.user;
  unread = signal(0);
  menu = false;
  dark = localStorage.getItem('shipguard.theme') === 'dark';
  private last: number | null = null;
  private timer: ReturnType<typeof setInterval> | undefined;

  nav: NavItem[] = [
    { path: '/dashboard', label: 'Dashboard', icon: '▦' },
    { path: '/shipments', label: 'Shipments', icon: '📦' },
    { path: '/risk', label: 'Risk review', icon: '🛡' },
    { path: '/reconciliation', label: 'Reconciliation', icon: '⚖' },
    { path: '/notifications', label: 'Notifications', icon: '🔔' },
    { path: '/settings', label: 'Settings', icon: '⚙' },
    { path: '/audit', label: 'Audit log', icon: '☰', roles: ['SHIPPER_ADMIN', 'PLATFORM_ADMIN', 'SUPPORT'] },
  ];
  visibleNav = () => this.nav.filter((n) => !n.roles || this.auth.can(...n.roles));

  ngOnInit() {
    this.applyTheme();
    this.poll();
    this.timer = setInterval(() => this.poll(), 20000);
  }
  ngOnDestroy() { clearInterval(this.timer); }

  /** Polls the unread counter; when it grows, shows a toast with the newest notification. */
  private poll() {
    this.api.unread().subscribe({
      next: ({ count }) => {
        if (this.last !== null && count > this.last) {
          this.api.notifications({ size: 1, unreadOnly: true }).subscribe((p) => {
            const n = p.items[0];
            if (n) this.toast.show(n.message ?? '', n.severity === 'CRITICAL' ? 'error' : n.severity === 'WARNING' ? 'warning' : 'info', n.title);
          });
        }
        this.last = count;
        this.unread.set(count);
      },
      error: () => { /* ignore polling errors */ },
    });
  }

  toggleTheme() { this.dark = !this.dark; localStorage.setItem('shipguard.theme', this.dark ? 'dark' : 'light'); this.applyTheme(); }
  private applyTheme() { document.documentElement.dataset['theme'] = this.dark ? 'dark' : 'light'; }
  go(path: string) { this.router.navigateByUrl(path); }
  async logout() { this.menu = false; await this.auth.logout(); this.router.navigateByUrl('/login'); }
}
