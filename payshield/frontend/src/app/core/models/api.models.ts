// Contratos de la API. Ningún modelo contiene PAN completo, PanHash, CVV ni PIN.

export type BatchStatus = 'Pending' | 'Completed' | 'Approved' | 'Failed';

export const BATCH_STATUSES: readonly BatchStatus[] = ['Pending', 'Completed', 'Approved', 'Failed'];

/** Estados que admiten reprocesar rechazos (regla del backend). */
export const RETRYABLE_BATCH_STATUSES: readonly BatchStatus[] = ['Pending', 'Completed'];

export interface PagedResult<T> {
  readonly items: readonly T[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

export interface DashboardKpis {
  readonly totalSettledVolume: number;
  readonly commissionsRetained: number;
  /** Proporción entre 0 y 1. */
  readonly rejectionRate: number;
  readonly activeMerchants: number;
}

export interface Merchant {
  readonly merchantId: number;
  readonly businessName: string;
  readonly taxId: string;
  readonly commissionRate: number;
  readonly status: string;
  readonly maxDailyLimit: number;
  readonly todayVolume: number;
}

export interface Batch {
  readonly batchId: number;
  readonly batchDate: string;
  readonly totalTransactions: number;
  readonly totalGrossAmount: number;
  readonly totalCommissionAmount: number;
  readonly status: BatchStatus;
}

export interface Transaction {
  readonly transactionId: number;
  readonly batchId: number;
  readonly merchantId: number;
  readonly merchantName: string;
  /** Formato 453201******8899: solo 6 primeros y 4 últimos dígitos. */
  readonly maskedPan: string;
  readonly grossAmount: number;
  readonly commissionAmount: number;
  readonly netAmount: number;
  readonly currency: string;
  readonly processedAt: string;
}

export interface FailedTransaction {
  readonly failedId: number;
  readonly batchId: number;
  readonly batchStatus: BatchStatus;
  readonly merchantId: number;
  readonly merchantName: string;
  readonly maskedPan: string;
  readonly attemptedAmount: number;
  readonly currency: string;
  readonly errorCode: string;
  readonly errorDetail: string;
  readonly retryCount: number;
  readonly createdAt: string;
}

export interface RetryResult {
  readonly failedId: number;
  readonly succeeded: boolean;
  readonly message: string;
  readonly transactionId: number | null;
  readonly retryCount: number;
  readonly errorCode: string;
  readonly errorDetail: string;
}

export interface ProblemDetails {
  readonly title?: string;
  readonly detail?: string;
  readonly status?: number;
  readonly correlationId?: string;
  readonly errors?: Readonly<Record<string, readonly string[]>>;
}
