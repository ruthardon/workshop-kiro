import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { NotificationService } from '../../core/notifications/notification.service';

@Component({
  selector: 'app-toasts',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="toasts" role="status" aria-live="polite">
      @for (toast of notifications.toasts(); track toast.id) {
        <div class="toast" [class]="'toast toast--' + toast.kind">
          <span>{{ toast.message }}</span>
          <button type="button" class="toast__close" aria-label="Cerrar" (click)="notifications.dismiss(toast.id)">×</button>
        </div>
      }
    </div>
  `,
  styles: `
    .toasts { position: fixed; right: 16px; bottom: 16px; display: flex; flex-direction: column; gap: 8px; z-index: 10; max-width: 380px; }
    .toast { display: flex; justify-content: space-between; gap: 12px; padding: 12px 14px; border-radius: 8px; color: #fff; box-shadow: 0 4px 14px rgb(0 0 0 / 25%); }
    .toast--success { background: var(--c-success); }
    .toast--error { background: var(--c-danger); }
    .toast--warning { background: var(--c-warning); color: #1f2937; }
    .toast--info { background: var(--c-primary); }
    .toast__close { background: none; border: 0; color: inherit; font-size: 1.1rem; cursor: pointer; }
  `,
})
export class ToastsComponent {
  protected readonly notifications = inject(NotificationService);
}
