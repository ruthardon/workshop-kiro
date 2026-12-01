import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { describeError } from '../../core/api/api.utils';
import { Batch, BatchStatus, DashboardKpis } from '../../core/models/api.models';
import { NotificationService } from '../../core/notifications/notification.service';
import { BatchesApi } from './batches.api';

/** Estado reactivo (Signals) de la vista Dashboard y Lotes. Se provee a nivel de componente. */
@Injectable()
export class BatchesStore {
  private readonly api = inject(BatchesApi);
  private readonly notifications = inject(NotificationService);

  readonly pageSize = 10;

  readonly kpis = signal<DashboardKpis | null>(null);
  readonly batches = signal<readonly Batch[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly status = signal<BatchStatus | ''>('');
  readonly from = signal('');
  readonly to = signal('');
  readonly loading = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly approving = signal<ReadonlySet<number>>(new Set<number>());

  readonly pendingOnPage = computed(() => this.batches().filter((b) => b.status === 'Pending').length);

  async loadAll(): Promise<void> {
    await Promise.all([this.loadKpis(), this.loadBatches()]);
  }

  async loadKpis(): Promise<void> {
    try {
      this.kpis.set(await firstValueFrom(this.api.getKpis()));
    } catch (error: unknown) {
      this.loadError.set(describeError(error, 'No se pudieron cargar los indicadores.'));
    }
  }

  async loadBatches(): Promise<void> {
    this.loading.set(true);
    this.loadError.set(null);
    try {
      const result = await firstValueFrom(
        this.api.listBatches({
          from: this.from(),
          to: this.to(),
          status: this.status(),
          page: this.page(),
          pageSize: this.pageSize,
        }),
      );
      this.batches.set(result.items);
      this.totalCount.set(result.totalCount);
    } catch (error: unknown) {
      this.loadError.set(describeError(error, 'No se pudieron cargar los lotes.'));
    } finally {
      this.loading.set(false);
    }
  }

  async applyFilters(status: BatchStatus | '', from: string, to: string): Promise<void> {
    this.status.set(status);
    this.from.set(from);
    this.to.set(to);
    this.page.set(1);
    await this.loadBatches();
  }

  async goToPage(page: number): Promise<void> {
    this.page.set(page);
    await this.loadBatches();
  }

  async approve(batchId: number): Promise<void> {
    this.approving.update((ids) => new Set(ids).add(batchId));
    try {
      const updated = await firstValueFrom(this.api.approve(batchId));
      this.batches.update((list) => list.map((b) => (b.batchId === updated.batchId ? updated : b)));
      this.notifications.show('success', `Lote ${batchId} aprobado.`);
    } catch (error: unknown) {
      // El interceptor ya mostró el aviso. Se recarga para reflejar el estado real (por ejemplo, 409).
      this.loadError.set(describeError(error, `No se pudo aprobar el lote ${batchId}.`));
      await this.loadBatches();
    } finally {
      this.approving.update((ids) => {
        const next = new Set(ids);
        next.delete(batchId);
        return next;
      });
    }
  }
}
