import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL, toHttpParams } from '../../core/api/api.utils';
import { Batch, BatchStatus, DashboardKpis, PagedResult } from '../../core/models/api.models';

export interface BatchFilters {
  readonly from: string;
  readonly to: string;
  readonly status: BatchStatus | '';
  readonly page: number;
  readonly pageSize: number;
}

@Injectable({ providedIn: 'root' })
export class BatchesApi {
  private readonly http = inject(HttpClient);

  getKpis(): Observable<DashboardKpis> {
    return this.http.get<DashboardKpis>(`${API_BASE_URL}/dashboard/kpis`);
  }

  listBatches(filters: BatchFilters): Observable<PagedResult<Batch>> {
    const params = toHttpParams({
      from: filters.from,
      to: filters.to,
      status: filters.status,
      page: filters.page,
      pageSize: filters.pageSize,
    });
    return this.http.get<PagedResult<Batch>>(`${API_BASE_URL}/batches`, { params });
  }

  approve(batchId: number): Observable<Batch> {
    return this.http.post<Batch>(`${API_BASE_URL}/batches/${batchId}/approve`, null);
  }
}
