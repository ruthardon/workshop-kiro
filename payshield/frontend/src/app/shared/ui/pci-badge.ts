import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Muestra el PAN enmascarado junto a la insignia de cumplimiento PCI DSS. */
@Component({
  selector: 'app-pci-badge',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span class="pan">{{ maskedPan() }}</span>
    <span class="badge badge--pci" title="PAN enmascarado: solo 6 primeros y 4 últimos dígitos (PCI DSS v4.0, Req. 3)">
      PCI
    </span>
  `,
  styles: `
    :host { display: inline-flex; align-items: center; gap: 8px; white-space: nowrap; }
    .pan { font-family: ui-monospace, Menlo, Consolas, monospace; }
  `,
})
export class PciBadgeComponent {
  readonly maskedPan = input.required<string>();
}
