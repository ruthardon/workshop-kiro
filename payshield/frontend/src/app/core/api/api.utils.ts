import { HttpParams } from '@angular/common/http';
import { ProblemDetails } from '../models/api.models';

/** Base de la API. En desarrollo, proxy.conf.json la redirige al backend. */
export const API_BASE_URL = '/api';

export type QueryValue = string | number | null | undefined;

/** Construye HttpParams omitiendo valores nulos o vacíos. */
export function toHttpParams(values: Readonly<Record<string, QueryValue>>): HttpParams {
  let params = new HttpParams();
  for (const [key, value] of Object.entries(values)) {
    if (value !== null && value !== undefined && value !== '') {
      params = params.set(key, String(value));
    }
  }
  return params;
}

export function isProblemDetails(value: unknown): value is ProblemDetails {
  return typeof value === 'object' && value !== null;
}

/** Mensaje legible a partir de cualquier error capturado. */
export function describeError(error: unknown, fallback = 'Ocurrió un error inesperado.'): string {
  if (typeof error === 'object' && error !== null && 'error' in error) {
    const body: unknown = (error as { error: unknown }).error;
    if (isProblemDetails(body)) {
      const validation = body.errors ? Object.values(body.errors).flat().join(' ') : '';
      return body.detail ?? (validation || body.title) ?? fallback;
    }
  }
  return error instanceof Error ? error.message : fallback;
}

/** GUID v4. Usa crypto.randomUUID cuando el contexto es seguro y getRandomValues como respaldo. */
export function newCorrelationId(): string {
  if (typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}
