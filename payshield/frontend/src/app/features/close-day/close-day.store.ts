import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { describeError } from '../../core/api/api.utils';
import { Batch, FailedTransaction, RETRYABLE_BATCH_STATUSES, Transaction } from '../../core/models/api.models';
import { NotificationService } from '../../core/notifications/notification.service';
import { BatchesApi } from '../batches/batches.api';
import { DlqApi } from '../dlq/dlq.api';
import { TransactionsApi } from '../transactions/transactions.api';

export interface MerchantSummary {
  readonly merchantName: string;
  readonly count: number;
  readonly gross: number;
}

/** Estado de la pantalla "Cierre del día": un lote seleccionado con sus rechazos y transacciones. */
@Injectable()
export class CloseDayStore {
  private readonly batchesApi = inject(BatchesApi);
  private readonly transactionsApi = inject(TransactionsApi);
  private readonly dlqApi = inject(DlqApi);
  private readonly notifications = inject(NotificationService);

  readonly batches = signal<readonly Batch[]>([]);
  readonly selectedId = signal<number | null>(null);
  readonly failed = signal<readonly FailedTransaction[]>([]);
  readonly transactions = signal<readonly Transaction[]>([]);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly loadError = signal<string | null>(null);

  readonly batch = computed(() => this.batches().find((b) => b.batchId === this.selectedId()) ?? null);
  readonly canRetry = computed(() => {
    const batch = this.batch();
    return batch !== null && RETRYABLE_BATCH_STATUSES.includes(batch.status);
  });
  readonly canApprove = computed(() => this.batch()?.status === 'Pending');

  /** Cuántos comercios y cuánto aporta cada uno al lote. */
  readonly byMerchant = computed<readonly MerchantSummary[]>(() => {
    const map = new Map<string, MerchantSummary>();
    for (const tx of this.transactions()) {
      const current = map.get(tx.merchantName) ?? { merchantName: tx.merchantName, count: 0, gross: 0 };
      map.set(tx.merchantName, { ...current, count: current.count + 1, gross: current.gross + tx.grossAmount });
    }
    return [...map.values()].sort((a, b) => b.gross - a.gross);
  });

  async init(): Promise<void> {
    await this.loadBatches();
    const list = this.batches();
    const initial = list.find((b) => b.status === 'Pending') ?? list[0];
    if (initial) {
      await this.select(initial.batchId);
    }
  }

  async select(batchId: number): Promise<void> {
    this.selectedId.set(batchId);
    await this.loadDetail();
  }

  async retry(failedId: number): Promise<void> {
    this.busy.set(true);
    try {
      const result = await firstValueFrom(this.dlqApi.retry(failedId));
      if (result.succeeded) {
        this.notifications.show('success', `Rechazo ${failedId} recuperado: ahora es la transacción #${result.transactionId}.`);
      } else {
        this.notifications.show('warning', `Rechazo ${failedId} no se pudo recuperar: ${result.message}`);
      }
    } catch (error: unknown) {
      this.loadError.set(describeError(error, `No se pudo reprocesar el rechazo ${failedId}.`));
    } finally {
      await this.refresh();
      this.busy.set(false);
    }
  }

  async approve(): Promise<void> {
    const batchId = this.selectedId();
    if (batchId === null) {
      return;
    }
    this.busy.set(true);
    try {
      await firstValueFrom(this.batchesApi.approve(batchId));
      this.notifications.show('success', `Lote ${batchId} aprobado. Queda cerrado en solo lectura.`);
    } catch (error: unknown) {
      this.loadError.set(describeError(error, `No se pudo aprobar el lote ${batchId}.`));
    } finally {
      await this.refresh();
      this.busy.set(false);
    }
  }

  /** Recarga totales del lote, rechazos y transacciones tras cualquier acción. */
  private async refresh(): Promise<void> {
    await Promise.all([this.loadBatches(), this.loadDetail()]);
  }

  private async loadBatches(): Promise<void> {
    try {
      const result = await firstValueFrom(
        this.batchesApi.listBatches({ from: '', to: '', status: '', page: 1, pageSize: 31 }),
      );
      this.batches.set(result.items);
    } catch (error: unknown) {
      this.loadError.set(describeError(error, 'No se pudieron cargar los lotes.'));
    }
  }

  private async loadDetail(): Promise<void> {
    const batchId = this.selectedId();
    if (batchId === null) {
      return;
    }
    this.loading.set(true);
    this.loadError.set(null);
    try {
      const [failed, transactions] = await Promise.all([
        firstValueFrom(this.dlqApi.listFailed(1, 100, batchId)),
        firstValueFrom(
          this.transactionsApi.listTransactions({
            merchantId: null, batchId, maskedPan: '', panHash: '', page: 1, pageSize: 100,
          }),
        ),
      ]);
      // Si el usuario cambió de lote mientras cargaba, se descarta la respuesta vieja.
      if (this.selectedId() === batchId) {
        this.failed.set(failed.items);
        this.transactions.set(transactions.items);
      }
    } catch (error: unknown) {
      this.loadError.set(describeError(error, 'No se pudo cargar el detalle del lote.'));
    } finally {
      this.loading.set(false);
    }
  }
}
