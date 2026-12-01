import { CurrencyPipe, DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { BatchStatus } from '../../core/models/api.models';
import { PciBadgeComponent } from '../../shared/ui/pci-badge';
import { StatusBadgeComponent } from '../../shared/ui/status-badge';
import { BatchPickerComponent } from './batch-picker';
import { CloseDayStore } from './close-day.store';
import { StepCardComponent, StepState } from './step-card';

const STATUS_HELP: Readonly<Record<BatchStatus, string>> = {
  Pending: 'Pendiente: reprocesa los rechazos recuperables y luego aprueba el lote.',
  Completed: 'Completado por el batch: admite reprocesos, pero solo los lotes Pendientes se aprueban.',
  Approved: 'Aprobado: el lote está cerrado y queda en solo lectura.',
  Failed: 'Fallido: el batch no terminó. El lote queda en solo lectura.',
};

/** Pantalla guiada: elegir un día, recuperar rechazos, revisar transacciones y aprobar. */
@Component({
  selector: 'app-close-day-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [CloseDayStore],
  imports: [CurrencyPipe, DatePipe, PciBadgeComponent, StatusBadgeComponent, BatchPickerComponent, StepCardComponent],
  template: `
    <section class="page">
      <header>
        <h1>Cierre del día</h1>
        <p class="page__subtitle">
          Un <strong>lote</strong> agrupa todas las ventas de un día, de todos los comercios. Elige un día y sigue los pasos.
        </p>
      </header>

      @if (store.loadError(); as message) {
        <div class="alert" role="alert">{{ message }}</div>
      }

      <app-batch-picker [batches]="store.batches()" [selectedId]="store.selectedId()" (pick)="onPick($event)" />

      @if (store.batch(); as batch) {
        <section class="card summary">
          <div>
            <h2>Lote #{{ batch.batchId }} · {{ batch.batchDate | date: 'dd/MM/yyyy' : 'UTC' }}</h2>
            <p class="muted summary__help">{{ statusHelp()[batch.status] }}</p>
          </div>
          <app-status-badge [status]="batch.status" />
          <dl class="summary__figures">
            <div><dt>Transacciones</dt><dd>{{ batch.totalTransactions }}</dd></div>
            <div><dt>Comercios</dt><dd>{{ store.byMerchant().length }}</dd></div>
            <div><dt>Monto bruto</dt><dd>{{ batch.totalGrossAmount | currency: 'DOP' : 'symbol-narrow' }}</dd></div>
            <div><dt>Comisión</dt><dd>{{ batch.totalCommissionAmount | currency: 'DOP' : 'symbol-narrow' }}</dd></div>
            <div><dt>Rechazos pendientes</dt><dd [class.danger]="store.failed().length > 0">{{ store.failed().length }}</dd></div>
          </dl>
        </section>

        <app-step-card [number]="1" title="Recuperar rechazos"
                       help="Ventas del día que fallaron. Si se recuperan, pasan al paso 2 y suman al lote."
                       [state]="step1State()">
          @for (item of store.failed(); track item.failedId) {
            <div class="row">
              <div class="row__main">
                <strong class="danger">{{ item.errorCode }}</strong>
                <span class="muted">{{ item.errorDetail }}</span>
              </div>
              <span>{{ item.merchantName }}</span>
              <app-pci-badge [maskedPan]="item.maskedPan" />
              <strong class="num">{{ item.attemptedAmount | currency: item.currency : 'symbol-narrow' }}</strong>
              <span class="muted">{{ item.retryCount }} intento(s)</span>
              @if (store.canRetry()) {
                <button class="btn btn--danger" type="button" [disabled]="store.busy()" (click)="store.retry(item.failedId)">
                  Reprocesar
                </button>
              }
            </div>
          } @empty {
            <p class="muted">Este lote no tiene rechazos pendientes.</p>
          }
          @if (!store.canRetry() && store.failed().length > 0) {
            <p class="muted">El lote está cerrado: estos rechazos ya no se pueden reprocesar.</p>
          }
        </app-step-card>

        <app-step-card [number]="2" title="Revisar transacciones"
                       help="Ventas aprobadas del lote. Cada una pertenece a un comercio." [state]="step2State()">
          <div class="chips">
            @for (m of store.byMerchant(); track m.merchantName) {
              <span class="chip">{{ m.merchantName }} · {{ m.count }} · {{ m.gross | currency: 'DOP' : 'symbol-narrow' }}</span>
            }
          </div>
          <div class="table-wrap">
            <table class="table">
              <thead>
                <tr>
                  <th>#</th><th>Hora (UTC)</th><th>Comercio</th><th>Tarjeta</th>
                  <th class="num">Bruto</th><th class="num">Comisión</th><th class="num">Neto</th>
                </tr>
              </thead>
              <tbody>
                @for (tx of store.transactions(); track tx.transactionId) {
                  <tr>
                    <td>{{ tx.transactionId }}</td>
                    <td>{{ tx.processedAt | date: 'HH:mm' : 'UTC' }}</td>
                    <td>{{ tx.merchantName }}</td>
                    <td><app-pci-badge [maskedPan]="tx.maskedPan" /></td>
                    <td class="num">{{ tx.grossAmount | currency: tx.currency : 'symbol-narrow' }}</td>
                    <td class="num">{{ tx.commissionAmount | currency: tx.currency : 'symbol-narrow' }}</td>
                    <td class="num">{{ tx.netAmount | currency: tx.currency : 'symbol-narrow' }}</td>
                  </tr>
                } @empty {
                  <tr><td class="empty" colspan="7">Sin transacciones en este lote.</td></tr>
                }
              </tbody>
            </table>
          </div>
        </app-step-card>

        <app-step-card [number]="3" title="Aprobar lote"
                       help="Visto bueno final para pagar a los comercios. Después el lote no admite cambios."
                       [state]="step3State()">
          @if (store.canApprove()) {
            @if (confirming()) {
              @if (store.failed().length > 0) {
                <div class="alert">
                  Quedan {{ store.failed().length }} rechazo(s) sin recuperar. Si apruebas ahora, ya no podrán reprocesarse.
                </div>
              }
              <div class="actions">
                <button class="btn btn--primary" type="button" [disabled]="store.busy()" (click)="approve()">
                  Sí, aprobar lote #{{ batch.batchId }}
                </button>
                <button class="btn" type="button" (click)="confirming.set(false)">Cancelar</button>
              </div>
            } @else {
              <div class="actions">
                <button class="btn btn--primary" type="button" [disabled]="store.busy()" (click)="confirming.set(true)">
                  Aprobar lote
                </button>
              </div>
            }
          } @else if (batch.status === 'Approved') {
            <p class="ok">✓ Lote aprobado.</p>
          } @else {
            <p class="muted">Solo los lotes en estado Pendiente se aprueban.</p>
          }
        </app-step-card>
      } @else if (!store.loading()) {
        <p class="card muted">No hay lotes registrados.</p>
      }
    </section>
  `,
  styles: `
    .summary { display: grid; grid-template-columns: 1fr auto; gap: 12px; align-items: start; }
    .summary h2 { margin: 0; }
    .summary__help { margin: 4px 0 0; }
    .summary__figures { grid-column: 1 / -1; display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 12px; margin: 0; }
    dt { font-size: 0.72rem; text-transform: uppercase; color: var(--c-muted); }
    dd { margin: 2px 0 0; font-size: 1.15rem; font-weight: 600; font-variant-numeric: tabular-nums; }
    .row { display: grid; grid-template-columns: 2fr 1.3fr auto auto auto auto; gap: 14px; align-items: center;
      padding: 10px 0; border-bottom: 1px solid var(--c-border); }
    .row__main { display: flex; flex-direction: column; }
    .num { text-align: right; font-variant-numeric: tabular-nums; }
    .danger { color: var(--c-danger); }
    .ok { color: var(--c-success); font-weight: 600; margin: 0; }
    .chips { display: flex; flex-wrap: wrap; gap: 8px; }
    .chip { padding: 4px 10px; border-radius: 999px; background: #eef2ff; color: #3730a3; font-size: 0.82rem; }
    .actions { display: flex; gap: 8px; }
  `,
})
export class CloseDayPageComponent implements OnInit {
  protected readonly store = inject(CloseDayStore);
  protected readonly confirming = signal(false);
  protected readonly statusHelp = signal(STATUS_HELP);

  protected readonly step1State = computed<StepState>(() =>
    !this.store.canRetry() ? 'locked' : this.store.failed().length === 0 ? 'done' : 'todo',
  );
  protected readonly step2State = computed<StepState>(() => (this.store.canApprove() ? 'todo' : 'locked'));
  protected readonly step3State = computed<StepState>(() =>
    this.store.batch()?.status === 'Approved' ? 'done' : this.store.canApprove() ? 'todo' : 'locked',
  );

  ngOnInit(): void {
    void this.store.init();
  }

  protected onPick(batchId: number): void {
    this.confirming.set(false);
    void this.store.select(batchId);
  }

  protected approve(): void {
    this.confirming.set(false);
    void this.store.approve();
  }
}
