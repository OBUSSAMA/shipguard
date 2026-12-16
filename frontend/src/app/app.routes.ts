import { Routes } from '@angular/router';
import { authGuard, guestGuard, roleGuard } from './core';

// Every page is lazy-loaded. Guards enforce login and roles (the API enforces them again).
export const routes: Routes = [
  { path: 'login', canActivate: [guestGuard], loadComponent: () => import('./pages/login.component').then((m) => m.LoginComponent) },
  {
    path: '',
    canActivate: [authGuard],
    loadComponent: () => import('./shell.component').then((m) => m.ShellComponent),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      { path: 'dashboard', loadComponent: () => import('./pages/dashboard.component').then((m) => m.DashboardComponent) },
      { path: 'shipments', loadComponent: () => import('./pages/shipments.component').then((m) => m.ShipmentsComponent) },
      { path: 'risk', loadComponent: () => import('./pages/risk.component').then((m) => m.RiskComponent) },
      { path: 'risk/:id', loadComponent: () => import('./pages/risk-detail.component').then((m) => m.RiskDetailComponent) },
      { path: 'reconciliation', loadComponent: () => import('./pages/reconciliation.component').then((m) => m.ReconciliationComponent) },
      { path: 'notifications', loadComponent: () => import('./pages/notifications.component').then((m) => m.NotificationsComponent) },
      { path: 'settings', loadComponent: () => import('./pages/settings.component').then((m) => m.SettingsComponent) },
      { path: 'audit', canActivate: [roleGuard('SHIPPER_ADMIN', 'PLATFORM_ADMIN', 'SUPPORT')], loadComponent: () => import('./pages/audit.component').then((m) => m.AuditComponent) },
    ],
  },
  { path: '**', redirectTo: '' },
];
