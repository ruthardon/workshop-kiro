import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { describeError, isProblemDetails } from '../api/api.utils';
import { NotificationService } from '../notifications/notification.service';
import { CORRELATION_HEADER } from './correlation-id.interceptor';

/** Manejo global de errores HTTP: muestra un aviso con el CorrelationId y relanza el error. */
export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  const notifications = inject(NotificationService);

  return next(req).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse) {
        const body: unknown = error.error;
        const correlationId =
          (isProblemDetails(body) ? body.correlationId : undefined) ??
          error.headers.get(CORRELATION_HEADER) ??
          req.headers.get(CORRELATION_HEADER);
        const message =
          error.status === 0
            ? 'No hay conexión con el servidor.'
            : describeError(error, `Error ${error.status}.`);
        notifications.show(
          'error',
          correlationId ? `${message} (ref. ${correlationId.slice(0, 8)})` : message,
        );
      }
      return throwError(() => error);
    }),
  );
};
