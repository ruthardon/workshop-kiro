import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { KpiCardComponent } from '../../shared/ui/kpi-card';
import { DlqAlertCardComponent } from './dlq-alert-card';
import { DlqStore } from './dlq.store';

@Component({
  selector: 'app-dlq-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [DlqStore],
  imports: [CurrencyPipe, KpiCardComponent, DlqAlertCardComponent],
  template: `
    <section class="page">
      <header>
        <h1>Gestión de Rechazos (DLQ)</h1>
        <p class="page__subtitle">Transacciones rechazadas durante el batch, pendientes de reproceso.</p>
      </header>

      @if (store.loadError(); as message) {
        <div class="alert" role="alert">{{ message }}</div>
      }

      <div class="grid-kpis">
        <app-kpi-card label="Pendientes en DLQ" [tone]="store.pendingTotal() > 0 ? 'danger' : 'success'"
                      [value]="store.pendingTotal().toString()" />
        <app-kpi-card label="Monto en riesgo" hint="Suma de los rechazos listados"
                      [value]="(store.amountAtRisk() | currency: 'DOP' : 'symbol-narrow') ?? ''" />
        <app-kpi-card label="Reprocesadas (sesión)" tone="success" [value]="store.resolvedInSession().toString()" />
        <app-kpi-card label="Reintentos rechazados (sesión)" [value]="store.rejectedInSession().toString()" />
      </div>

      @if (store.truncated()) {
        <p class="muted">Se muestran los {{ store.items().length }} rechazos más recientes de {{ store.pendingTotal() }}.</p>
      }

      <div class="dlq-grid">
        @for (item of store.items(); track item.failedId) {
          <app-dlq-alert-card [item]="item" [busy]="store.retrying().has(item.failedId)"
                              (retry)="store.retry($event)" />
        } @empty {
          @if (!store.loading()) {
            <p class="card muted">No hay transacciones pendientes en la DLQ.</p>
          }
        }
      </div>
    </section>
  `,
  styles: `
    .dlq-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(340px, 1fr)); gap: 14px; }
  `,
})
export class DlqPageComponent implements OnInit {
  protected readonly store = inject(DlqStore);

  ngOnInit(): void {
    void this.store.load();
  }
}
