import { CurrencyPipe, DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { Transaction } from '../../core/models/api.models';
import { PciBadgeComponent } from '../../shared/ui/pci-badge';

@Component({
  selector: 'app-transactions-table',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CurrencyPipe, DatePipe, PciBadgeComponent],
  template: `
    <div class="table-wrap">
      <table class="table">
        <thead>
          <tr>
            <th>ID</th>
            <th>Fecha</th>
            <th>Comercio</th>
            <th>Tarjeta</th>
            <th class="num">Monto bruto</th>
            <th class="num">Comisión</th>
            <th class="num">Neto</th>
          </tr>
        </thead>
        <tbody>
          @for (tx of transactions(); track tx.transactionId) {
            <tr>
              <td>#{{ tx.transactionId }}</td>
              <td>{{ tx.processedAt | date: 'dd/MM/yyyy HH:mm' : 'UTC' }}</td>
              <td>{{ tx.merchantName }}</td>
              <td><app-pci-badge [maskedPan]="tx.maskedPan" /></td>
              <td class="num">{{ tx.grossAmount | currency: tx.currency : 'symbol-narrow' }}</td>
              <td class="num">{{ tx.commissionAmount | currency: tx.currency : 'symbol-narrow' }}</td>
              <td class="num">{{ tx.netAmount | currency: tx.currency : 'symbol-narrow' }}</td>
            </tr>
          } @empty {
            <tr><td class="empty" colspan="7">No se encontraron transacciones.</td></tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class TransactionsTableComponent {
  readonly transactions = input.required<readonly Transaction[]>();
}
