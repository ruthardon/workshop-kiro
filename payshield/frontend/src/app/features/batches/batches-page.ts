import { CurrencyPipe, PercentPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { BATCH_STATUSES, BatchStatus } from '../../core/models/api.models';
import { KpiCardComponent } from '../../shared/ui/kpi-card';
import { PaginatorComponent } from '../../shared/ui/paginator';
import { BatchesStore } from './batches.store';
import { BatchesTableComponent } from './batches-table';

/** Componente "smart": inyecta el store y orquesta la vista. */
@Component({
  selector: 'app-batches-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [BatchesStore],
  imports: [CurrencyPipe, PercentPipe, KpiCardComponent, PaginatorComponent, BatchesTableComponent],
  template: `
    <section class="page">
      <header>
        <h1>Dashboard y Lotes de Liquidación</h1>
        <p class="page__subtitle">Indicadores financieros y aprobación de lotes diarios.</p>
      </header>

      @if (store.loadError(); as message) {
        <div class="alert" role="alert">{{ message }}</div>
      }

      <div class="grid-kpis">
        @if (store.kpis(); as kpis) {
          <app-kpi-card label="Volumen liquidado" tone="success"
                        [value]="(kpis.totalSettledVolume | currency: 'DOP' : 'symbol-narrow') ?? ''" />
          <app-kpi-card label="Comisiones retenidas"
                        [value]="(kpis.commissionsRetained | currency: 'DOP' : 'symbol-narrow') ?? ''" />
          <app-kpi-card label="Tasa de rechazo" hint="Rechazos pendientes en la DLQ"
                        [tone]="kpis.rejectionRate > 0.1 ? 'danger' : 'default'"
                        [value]="(kpis.rejectionRate | percent: '1.1-2') ?? ''" />
          <app-kpi-card label="Comercios activos" [value]="kpis.activeMerchants.toString()" />
        } @else {
          <p class="muted">Cargando indicadores…</p>
        }
      </div>

      <section class="card">
        <h2>Lotes diarios</h2>
        <form class="toolbar" (submit)="onFilter($event, statusSelect.value, fromInput.value, toInput.value)">
          <label class="field">Estado
            <select #statusSelect [value]="store.status()">
              <option value="">Todos</option>
              @for (status of statuses; track status) {
                <option [value]="status">{{ status }}</option>
              }
            </select>
          </label>
          <label class="field">Desde
            <input #fromInput type="date" [value]="store.from()" />
          </label>
          <label class="field">Hasta
            <input #toInput type="date" [value]="store.to()" />
          </label>
          <button class="btn btn--primary" type="submit" [disabled]="store.loading()">Filtrar</button>
        </form>

        <app-batches-table [batches]="store.batches()" [approving]="store.approving()"
                           (approve)="store.approve($event)" />
        <app-paginator [page]="store.page()" [pageSize]="store.pageSize" [total]="store.totalCount()"
                       (pageChange)="store.goToPage($event)" />
      </section>
    </section>
  `,
})
export class BatchesPageComponent implements OnInit {
  protected readonly store = inject(BatchesStore);
  protected readonly statuses = BATCH_STATUSES;

  ngOnInit(): void {
    void this.store.loadAll();
  }

  protected onFilter(event: Event, status: string, from: string, to: string): void {
    event.preventDefault();
    const typed = BATCH_STATUSES.find((s) => s === status) ?? '';
    void this.store.applyFilters(typed satisfies BatchStatus | '', from, to);
  }
}
