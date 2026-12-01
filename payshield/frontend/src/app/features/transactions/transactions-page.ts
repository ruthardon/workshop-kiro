import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { KpiCardComponent } from '../../shared/ui/kpi-card';
import { PaginatorComponent } from '../../shared/ui/paginator';
import { TransactionsStore } from './transactions.store';
import { TransactionsTableComponent } from './transactions-table';

@Component({
  selector: 'app-transactions-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [TransactionsStore],
  imports: [CurrencyPipe, KpiCardComponent, PaginatorComponent, TransactionsTableComponent],
  template: `
    <section class="page">
      <header>
        <h1>Explorador de Transacciones</h1>
        <p class="page__subtitle">
          Consulta de transacciones aprobadas. Los números de tarjeta se muestran siempre enmascarados.
        </p>
      </header>

      @if (store.loadError(); as message) {
        <div class="alert" role="alert">{{ message }}</div>
      }

      <section class="card">
        <form class="toolbar"
              (submit)="onSearch($event, merchantSelect.value, cardInput)">
          <label class="field">Comercio
            <select #merchantSelect>
              <option value="">Todos los comercios</option>
              @for (merchant of store.merchants(); track merchant.merchantId) {
                <option [value]="merchant.merchantId" [selected]="merchant.merchantId === store.merchantId()">
                  {{ merchant.businessName }}
                </option>
              }
            </select>
          </label>
          <label class="field field--wide">Buscar tarjeta (PAN enmascarado o PanHash)
            <input #cardInput type="text" autocomplete="off" spellcheck="false" maxlength="64"
                   placeholder="453201******8899" />
            @if (store.searchError(); as error) {
              <span class="field__error" role="alert">{{ error }}</span>
            }
          </label>
          <button class="btn btn--primary" type="submit" [disabled]="store.loading()">Buscar</button>
        </form>
      </section>

      <div class="grid-kpis">
        <app-kpi-card label="Bruto (página)" [value]="(store.pageTotals().gross | currency: 'DOP' : 'symbol-narrow') ?? ''" />
        <app-kpi-card label="Comisión (página)" [value]="(store.pageTotals().commission | currency: 'DOP' : 'symbol-narrow') ?? ''" />
        <app-kpi-card label="Neto (página)" tone="success" [value]="(store.pageTotals().net | currency: 'DOP' : 'symbol-narrow') ?? ''" />
      </div>

      <section class="card">
        <app-transactions-table [transactions]="store.transactions()" />
        <app-paginator [page]="store.page()" [pageSize]="store.pageSize" [total]="store.totalCount()"
                       (pageChange)="store.goToPage($event)" />
      </section>
    </section>
  `,
})
export class TransactionsPageComponent implements OnInit {
  protected readonly store = inject(TransactionsStore);

  ngOnInit(): void {
    void this.store.init();
  }

  protected onSearch(event: Event, merchant: string, cardInput: HTMLInputElement): void {
    event.preventDefault();
    const merchantId = merchant === '' ? null : Number(merchant);
    void this.store.search(merchantId, cardInput.value).then(() => {
      // Si el texto parecía un PAN completo, se borra del campo para que no quede en el DOM.
      const search = this.store.cardSearch();
      if (search.kind === 'rejected' && search.sensitive) {
        cardInput.value = '';
      }
    });
  }
}
