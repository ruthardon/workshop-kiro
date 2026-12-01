import { CurrencyPipe, DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output, signal } from '@angular/core';
import { Batch } from '../../core/models/api.models';
import { StatusBadgeComponent } from '../../shared/ui/status-badge';

/** Componente "dumb": solo recibe datos y emite eventos. */
@Component({
  selector: 'app-batches-table',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CurrencyPipe, DatePipe, StatusBadgeComponent],
  template: `
    <div class="table-wrap">
      <table class="table">
        <thead>
          <tr>
            <th>Lote</th>
            <th>Fecha</th>
            <th class="num">Transacciones</th>
            <th class="num">Monto bruto</th>
            <th class="num">Comisión</th>
            <th>Estado</th>
            <th>Acción</th>
          </tr>
        </thead>
        <tbody>
          @for (batch of batches(); track batch.batchId) {
            <tr>
              <td>#{{ batch.batchId }}</td>
              <td>{{ batch.batchDate | date: 'dd/MM/yyyy' : 'UTC' }}</td>
              <td class="num">{{ batch.totalTransactions }}</td>
              <td class="num">{{ batch.totalGrossAmount | currency: 'DOP' : 'symbol-narrow' }}</td>
              <td class="num">{{ batch.totalCommissionAmount | currency: 'DOP' : 'symbol-narrow' }}</td>
              <td><app-status-badge [status]="batch.status" /></td>
              <td>
                @if (batch.status === 'Pending') {
                  @if (confirming() === batch.batchId) {
                    <button class="btn btn--primary" type="button" [disabled]="approving().has(batch.batchId)"
                            (click)="confirm(batch.batchId)">
                      Confirmar
                    </button>
                    <button class="btn" type="button" (click)="confirming.set(null)">Cancelar</button>
                  } @else {
                    <button class="btn" type="button" [disabled]="approving().has(batch.batchId)"
                            (click)="confirming.set(batch.batchId)">
                      Aprobar lote
                    </button>
                  }
                }
              </td>
            </tr>
          } @empty {
            <tr><td class="empty" colspan="7">No hay lotes para los filtros seleccionados.</td></tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class BatchesTableComponent {
  readonly batches = input.required<readonly Batch[]>();
  readonly approving = input.required<ReadonlySet<number>>();
  readonly approve = output<number>();

  protected readonly confirming = signal<number | null>(null);

  protected confirm(batchId: number): void {
    this.confirming.set(null);
    this.approve.emit(batchId);
  }
}
