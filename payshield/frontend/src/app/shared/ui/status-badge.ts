import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

const LABELS: Readonly<Record<string, string>> = {
  Pending: 'Pendiente',
  Completed: 'Completado',
  Approved: 'Aprobado',
  Failed: 'Fallido',
};

@Component({
  selector: 'app-status-badge',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="badge" [class]="'badge badge--' + status().toLowerCase()">{{ label() }}</span>`,
})
export class StatusBadgeComponent {
  readonly status = input.required<string>();
  protected readonly label = computed(() => LABELS[this.status()] ?? this.status());
}
