import { ChangeDetectionStrategy, Component, input } from '@angular/core';

export type KpiTone = 'default' | 'success' | 'danger';

@Component({
  selector: 'app-kpi-card',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <article class="card kpi" [class.kpi--danger]="tone() === 'danger'" [class.kpi--success]="tone() === 'success'">
      <span class="kpi__label">{{ label() }}</span>
      <strong class="kpi__value">{{ value() }}</strong>
      @if (hint()) {
        <span class="kpi__hint">{{ hint() }}</span>
      }
    </article>
  `,
  styles: `
    .kpi { display: flex; flex-direction: column; gap: 4px; border-left: 4px solid var(--c-primary); }
    .kpi--danger { border-left-color: var(--c-danger); }
    .kpi--success { border-left-color: var(--c-success); }
    .kpi__label { font-size: 0.8rem; color: var(--c-muted); text-transform: uppercase; letter-spacing: 0.04em; }
    .kpi__value { font-size: 1.6rem; font-variant-numeric: tabular-nums; }
    .kpi__hint { font-size: 0.8rem; color: var(--c-muted); }
  `,
})
export class KpiCardComponent {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly hint = input<string>('');
  readonly tone = input<KpiTone>('default');
}
