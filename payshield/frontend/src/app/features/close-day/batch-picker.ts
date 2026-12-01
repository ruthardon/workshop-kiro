import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { Batch } from '../../core/models/api.models';
import { StatusBadgeComponent } from '../../shared/ui/status-badge';

/** Selector de día: un botón por lote. */
@Component({
  selector: 'app-batch-picker',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, StatusBadgeComponent],
  template: `
    <div class="picker" role="tablist" aria-label="Lotes por día">
      @for (batch of batches(); track batch.batchId) {
        <button type="button" role="tab" class="picker__day" [class.picker__day--active]="batch.batchId === selectedId()"
                [attr.aria-selected]="batch.batchId === selectedId()" (click)="pick.emit(batch.batchId)">
          <strong>{{ batch.batchDate | date: 'EEE dd/MM' : 'UTC' }}</strong>
          <span class="muted">Lote #{{ batch.batchId }}</span>
          <app-status-badge [status]="batch.status" />
        </button>
      }
    </div>
  `,
  styles: `
    .picker { display: flex; gap: 10px; flex-wrap: wrap; }
    .picker__day { display: flex; flex-direction: column; align-items: flex-start; gap: 4px; padding: 10px 14px; min-width: 130px;
      background: var(--c-surface); border: 2px solid var(--c-border); border-radius: 10px; cursor: pointer; font: inherit; text-transform: capitalize; }
    .picker__day--active { border-color: var(--c-primary); box-shadow: 0 0 0 3px rgb(29 78 216 / 15%); }
  `,
})
export class BatchPickerComponent {
  readonly batches = input.required<readonly Batch[]>();
  readonly selectedId = input.required<number | null>();
  readonly pick = output<number>();
}
