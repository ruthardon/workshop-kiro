import { HttpInterceptorFn } from '@angular/common/http';
import { API_BASE_URL, newCorrelationId } from '../api/api.utils';

export const CORRELATION_HEADER = 'X-Correlation-Id';

/** Agrega un X-Correlation-Id único a cada llamada hacia la API. */
export const correlationIdInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.url.startsWith(API_BASE_URL) || req.headers.has(CORRELATION_HEADER)) {
    return next(req);
  }
  return next(req.clone({ setHeaders: { [CORRELATION_HEADER]: newCorrelationId() } }));
};
