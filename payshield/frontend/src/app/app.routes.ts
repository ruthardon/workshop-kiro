import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'cierre' },
  {
    path: 'cierre',
    title: 'PayShield · Cierre del día',
    loadComponent: () => import('./features/close-day/close-day-page').then((m) => m.CloseDayPageComponent),
  },
  {
    path: 'batches',
    title: 'PayShield · Lotes',
    loadComponent: () => import('./features/batches/batches-page').then((m) => m.BatchesPageComponent),
  },
  {
    path: 'transactions',
    title: 'PayShield · Transacciones',
    loadComponent: () =>
      import('./features/transactions/transactions-page').then((m) => m.TransactionsPageComponent),
  },
  {
    path: 'dlq',
    title: 'PayShield · Rechazos DLQ',
    loadComponent: () => import('./features/dlq/dlq-page').then((m) => m.DlqPageComponent),
  },
  { path: '**', redirectTo: 'cierre' },
];
