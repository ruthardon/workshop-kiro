import { CurrencyPipe, DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { FailedTransaction, RETRYABLE_BATCH_STATUSES } from '../../core/models/api.models';
import { PciBadgeComponent } from '../../shared/ui/pci-badge';

const ERROR_LABELS: Readonly<Record<string, string>> = {
  ISSUER_TIMEOUT: 'Timeout del emisor',
  NETWORK_ERROR: 'Error de red',
  INSUFFICIENT_FUNDS: 'Fondos insuficientes',
  CARD_EXPIRED: 'Tarjeta vencida',
  CARD_BLOCKED: 'Tarjeta bloqueada',
  MERCHANT_SUSPENDED: 'Comercio suspendido',
};

/** Componente "dumb": una alerta por transacción fallida. */
@Component({
  selector: 'app-dlq-alert-card',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CurrencyPipe, DatePipe, PciBadgeComponent],
  template: `
    <article class="card alert-card">
      <div class="alert-card__head">
        <strong class="alert-card__code">{{ errorLabel() }}</strong>
        <code>{{ item().errorCode }}</code>
      </div>
      <p class="alert-card__detail">{{ item().errorDetail }}</p>
      <dl class="alert-card__meta">
        <div><dt>Comercio</dt><dd>{{ item().merchantName }}</dd></div>
        <div><dt>Tarjeta</dt><dd><app-pci-badge [maskedPan]="item().maskedPan" /></dd></div>
        <div><dt>Monto</dt><dd>{{ item().attemptedAmount | currency: item().currency : 'symbol-narrow' }}</dd></div>
        <div><dt>Lote</dt><dd>#{{ item().batchId }}</dd></div>
        <div><dt>Reintentos</dt><dd>{{ item().retryCount }}</dd></div>
        <div><dt>Registrado</dt><dd>{{ item().createdAt | date: 'dd/MM/yyyy HH:mm' : 'UTC' }}</dd></div>
      </dl>
      @if (canRetry()) {
        <button class="btn btn--danger" type="button" [disabled]="busy()" (click)="retry.emit(item().failedId)">
          {{ busy() ? 'Reprocesando…' : 'Reprocesar Transacción' }}
        </button>
      } @else {
        <span class="muted">El lote #{{ item().batchId }} está cerrado ({{ item().batchStatus }}): no admite reprocesos.</span>
      }
    </article>
  `,
  styles: `
    .alert-card { border-left: 4px solid var(--c-danger); display: flex; flex-direction: column; gap: 10px; }
    .alert-card__head { display: flex; justify-content: space-between; align-items: center; gap: 8px; }
    .alert-card__code { color: var(--c-danger); }
    .alert-card__detail { margin: 0; color: var(--c-muted); }
    .alert-card__meta { display: grid; grid-template-columns: repeat(2, 1fr); gap: 8px 16px; margin: 0; }
    dt { font-size: 0.72rem; text-transform: uppercase; color: var(--c-muted); }
    dd { margin: 0; }
    button { align-self: flex-start; }
  `,
})
export class DlqAlertCardComponent {
  readonly item = input.required<FailedTransaction>();
  readonly busy = input(false);
  readonly retry = output<number>();

  protected readonly canRetry = computed(() => RETRYABLE_BATCH_STATUSES.includes(this.item().batchStatus));
  protected readonly errorLabel = computed(() => ERROR_LABELS[this.item().errorCode] ?? 'Transacción rechazada');
}
