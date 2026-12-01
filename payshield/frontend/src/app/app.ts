import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ToastsComponent } from './shared/ui/toasts';

@Component({
  selector: 'app-root',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ToastsComponent],
  template: `
    <header class="topbar">
      <span class="brand">PayShield</span>
      <nav>
        <a routerLink="/cierre" routerLinkActive="active">Cierre del día</a>
        <span class="sep" aria-hidden="true"></span>
        <a routerLink="/batches" routerLinkActive="active">Dashboard y Lotes</a>
        <a routerLink="/transactions" routerLinkActive="active">Transacciones</a>
        <a routerLink="/dlq" routerLinkActive="active">Rechazos DLQ</a>
      </nav>
    </header>
    <main>
      <router-outlet />
    </main>
    <app-toasts />
  `,
  styles: `
    .topbar { display: flex; align-items: center; gap: 32px; padding: 0 24px; height: 56px; background: #0f172a; color: #fff; }
    .brand { font-weight: 700; letter-spacing: 0.02em; }
    nav { display: flex; gap: 4px; }
    a { color: #cbd5e1; text-decoration: none; padding: 8px 12px; border-radius: 6px; }
    a:hover { background: #1e293b; }
    a.active { background: #1d4ed8; color: #fff; }
    .sep { width: 1px; background: #334155; margin: 8px 8px; }
  `,
})
export class App {}
