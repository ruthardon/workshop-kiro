import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL, toHttpParams } from '../../core/api/api.utils';
import { FailedTransaction, PagedResult, RetryResult } from '../../core/models/api.models';

@Injectable({ providedIn: 'root' })
export class DlqApi {
  private readonly http = inject(HttpClient);

  listFailed(page: number, pageSize: number, batchId: number | null = null): Observable<PagedResult<FailedTransaction>> {
    return this.http.get<PagedResult<FailedTransaction>>(`${API_BASE_URL}/transactions/failed`, {
      params: toHttpParams({ batchId, page, pageSize }),
    });
  }

  retry(failedId: number): Observable<RetryResult> {
    return this.http.post<RetryResult>(`${API_BASE_URL}/transactions/failed/${failedId}/retry`, null);
  }
}
