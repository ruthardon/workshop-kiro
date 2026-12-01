import { ChangeDetectionStrategy, Component, input } from '@angular/core';

export type StepState = 'todo' | 'done' | 'locked';

/** Contenedor numerado de un paso del flujo. */
@Component({
  selector: 'app-step-card',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="card step" [class.step--done]="state() === 'done'" [class.step--locked]="state() === 'locked'">
      <header class="step__head">
        <span class="step__num">{{ state() === 'done' ? '✓' : number() }}</span>
        <div>
          <h2>{{ title() }}</h2>
          <p class="muted step__help">{{ help() }}</p>
        </div>
      </header>
      <ng-content />
    </section>
  `,
  styles: `
    .step { display: flex; flex-direction: column; gap: 14px; }
    .step__head { display: flex; gap: 12px; align-items: flex-start; }
    .step__head h2 { margin: 0; }
    .step__help { margin: 2px 0 0; }
    .step__num { flex: none; width: 30px; height: 30px; border-radius: 50%; display: grid; place-items: center;
      background: var(--c-primary); color: #fff; font-weight: 700; }
    .step--done .step__num { background: var(--c-success); }
    .step--locked .step__num { background: var(--c-muted); }
  `,
})
export class StepCardComponent {
  readonly number = input.required<number>();
  readonly title = input.required<string>();
  readonly help = input('');
  readonly state = input<StepState>('todo');
}
