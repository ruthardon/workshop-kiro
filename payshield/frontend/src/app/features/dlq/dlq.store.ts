import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { describeError } from '../../core/api/api.utils';
import { FailedTransaction } from '../../core/models/api.models';
import { NotificationService } from '../../core/notifications/notification.service';
import { DlqApi } from './dlq.api';

@Injectable()
export class DlqStore {
  private readonly api = inject(DlqApi);
  private readonly notifications = inject(NotificationService);

  readonly pageSize = 50;

  readonly items = signal<readonly FailedTransaction[]>([]);
  /** Total de pendientes según el servidor; baja en tiempo real al reprocesar. */
  readonly pendingTotal = signal(0);
  readonly resolvedInSession = signal(0);
  readonly rejectedInSession = signal(0);
  readonly loading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly retrying = signal<ReadonlySet<number>>(new Set<number>());

  readonly amountAtRisk = computed(() => this.items().reduce((sum, item) => sum + item.attemptedAmount, 0));
  readonly truncated = computed(() => this.pendingTotal() > this.items().length);

  async load(): Promise<void> {
    this.loading.set(true);
    this.loadError.set(null);
    try {
      const result = await firstValueFrom(this.api.listFailed(1, this.pageSize));
      this.items.set(result.items);
      this.pendingTotal.set(result.totalCount);
    } catch (error: unknown) {
      this.loadError.set(describeError(error, 'No se pudo cargar la DLQ.'));
    } finally {
      this.loading.set(false);
    }
  }

  async retry(failedId: number): Promise<void> {
    this.retrying.update((ids) => new Set(ids).add(failedId));
    try {
      const result = await firstValueFrom(this.api.retry(failedId));
      if (result.succeeded) {
        this.items.update((list) => list.filter((item) => item.failedId !== failedId));
        this.pendingTotal.update((total) => Math.max(0, total - 1));
        this.resolvedInSession.update((count) => count + 1);
        this.notifications.show('success', `Rechazo ${failedId} reprocesado y movido a transacciones.`);
      } else {
        this.items.update((list) =>
          list.map((item) =>
            item.failedId === failedId
              ? { ...item, retryCount: result.retryCount, errorDetail: result.errorDetail }
              : item,
          ),
        );
        this.rejectedInSession.update((count) => count + 1);
        this.notifications.show('warning', `Rechazo ${failedId} no reprocesable: ${result.message}`);
      }
    } catch (error: unknown) {
      this.loadError.set(describeError(error, `No se pudo reprocesar el rechazo ${failedId}.`));
      // 404/409: el estado local quedó desactualizado.
      await this.load();
    } finally {
      this.retrying.update((ids) => {
        const next = new Set(ids);
        next.delete(failedId);
        return next;
      });
    }
  }
}
