import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { describeError } from '../../core/api/api.utils';
import { Merchant, Transaction } from '../../core/models/api.models';
import { CardSearch, parseCardSearch } from './card-search';
import { TransactionsApi } from './transactions.api';

@Injectable()
export class TransactionsStore {
  private readonly api = inject(TransactionsApi);

  readonly pageSize = 15;

  readonly merchants = signal<readonly Merchant[]>([]);
  readonly transactions = signal<readonly Transaction[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly merchantId = signal<number | null>(null);
  readonly cardSearch = signal<CardSearch>({ kind: 'none' });
  readonly loading = signal(false);
  readonly loadError = signal<string | null>(null);

  readonly searchError = computed(() => {
    const search = this.cardSearch();
    return search.kind === 'rejected' ? search.reason : null;
  });

  readonly pageTotals = computed(() =>
    this.transactions().reduce(
      (acc, t) => ({
        gross: acc.gross + t.grossAmount,
        commission: acc.commission + t.commissionAmount,
        net: acc.net + t.netAmount,
      }),
      { gross: 0, commission: 0, net: 0 },
    ),
  );

  async init(): Promise<void> {
    await Promise.all([this.loadMerchants(), this.loadTransactions()]);
  }

  async loadMerchants(): Promise<void> {
    try {
      this.merchants.set(await firstValueFrom(this.api.listMerchants()));
    } catch (error: unknown) {
      this.loadError.set(describeError(error, 'No se pudieron cargar los comercios.'));
    }
  }

  /** Aplica filtros. Si el texto de tarjeta es inválido no se llama a la API. */
  async search(merchantId: number | null, rawCardText: string): Promise<void> {
    const card = parseCardSearch(rawCardText);
    this.cardSearch.set(card);
    if (card.kind === 'rejected') {
      return;
    }
    this.merchantId.set(merchantId);
    this.page.set(1);
    await this.loadTransactions();
  }

  async goToPage(page: number): Promise<void> {
    this.page.set(page);
    await this.loadTransactions();
  }

  async loadTransactions(): Promise<void> {
    const card = this.cardSearch();
    this.loading.set(true);
    this.loadError.set(null);
    try {
      const result = await firstValueFrom(
        this.api.listTransactions({
          merchantId: this.merchantId(),
          maskedPan: card.kind === 'maskedPan' ? card.value : '',
          panHash: card.kind === 'panHash' ? card.value : '',
          page: this.page(),
          pageSize: this.pageSize,
        }),
      );
      this.transactions.set(result.items);
      this.totalCount.set(result.totalCount);
    } catch (error: unknown) {
      this.loadError.set(describeError(error, 'No se pudieron cargar las transacciones.'));
    } finally {
      this.loading.set(false);
    }
  }
}
