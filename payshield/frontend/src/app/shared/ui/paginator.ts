import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

@Component({
  selector: 'app-paginator',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <nav class="pager" aria-label="Paginación">
      <span>{{ total() }} registros · página {{ page() }} de {{ totalPages() }}</span>
      <span class="pager__actions">
        <button class="btn" type="button" [disabled]="page() <= 1" (click)="pageChange.emit(page() - 1)">
          Anterior
        </button>
        <button class="btn" type="button" [disabled]="page() >= totalPages()" (click)="pageChange.emit(page() + 1)">
          Siguiente
        </button>
      </span>
    </nav>
  `,
  styles: `
    .pager { display: flex; justify-content: space-between; align-items: center; padding-top: 12px; color: var(--c-muted); }
    .pager__actions { display: flex; gap: 8px; }
  `,
})
export class PaginatorComponent {
  readonly page = input.required<number>();
  readonly pageSize = input.required<number>();
  readonly total = input.required<number>();
  readonly pageChange = output<number>();

  protected readonly totalPages = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize())));
}
