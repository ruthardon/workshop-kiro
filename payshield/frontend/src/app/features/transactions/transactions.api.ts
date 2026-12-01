import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL, toHttpParams } from '../../core/api/api.utils';
import { Merchant, PagedResult, Transaction } from '../../core/models/api.models';

export interface TransactionFilters {
  readonly merchantId: number | null;
  readonly batchId?: number | null;
  readonly maskedPan: string;
  readonly panHash: string;
  readonly page: number;
  readonly pageSize: number;
}

@Injectable({ providedIn: 'root' })
export class TransactionsApi {
  private readonly http = inject(HttpClient);

  listMerchants(): Observable<readonly Merchant[]> {
    return this.http.get<readonly Merchant[]>(`${API_BASE_URL}/merchants`);
  }

  listTransactions(filters: TransactionFilters): Observable<PagedResult<Transaction>> {
    const params = toHttpParams({
      merchantId: filters.merchantId,
      batchId: filters.batchId,
      maskedPan: filters.maskedPan,
      panHash: filters.panHash,
      page: filters.page,
      pageSize: filters.pageSize,
    });
    return this.http.get<PagedResult<Transaction>>(`${API_BASE_URL}/transactions`, { params });
  }
}
