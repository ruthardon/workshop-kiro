---
inclusion: fileMatch
fileMatchPattern: "**/*.{ts,html}"
---

# Frontend Angular 17+

Fuente: `docs/ingenieria-estandares-corp.md` sección 4. Las reglas de `pci-security.md` (sección Frontend) también aplican.

## Arquitectura y organización
- Todo componente, directiva o pipe nuevo es `standalone: true`. **Prohibido** crear `NgModules` nuevos, salvo integración estricta con librerías de terceros sin soporte.
- Organización feature-driven por dominio (`/features/settlements`, `/features/transactions`) con *lazy loading* (`loadComponent` o `loadChildren`). Elementos compartidos y presentacionales en `/shared`; servicios transversales en `/core`.
- Separar componentes **smart** (inyectan servicios, manejan estado y HTTP) de **dumb** (solo reciben datos con `input()` y emiten eventos con `output()`).

## Estado y reactividad
- Estado local y derivado con `signal()`, `computed()` y `effect()`. Reservar **RxJS** para flujos asíncronos complejos, HTTP y combinación de streams.
- **Prohibido** `.subscribe()` manual sin gestionar su ciclo de vida. Usar el pipe `async`, `toSignal()` o `takeUntilDestroyed()`.
- Todo componente usa `changeDetection: ChangeDetectionStrategy.OnPush`.

## Tipado y calidad
- `tsconfig.json` con `strict: true`. **Prohibido `any`**: usar `unknown` con *type guards* o interfaces estrictas.
- Plantillas con control flow nativo: `@if`, `@for` (con `track` obligatorio), `@switch`. No usar `*ngIf` ni `*ngFor`.
- Token `Bearer`, manejo global de errores HTTP y cabecera de trazabilidad `X-Correlation-Id` se centralizan en `HttpInterceptorFn` (interceptores funcionales).

## Recordatorio PCI (frontend)
- No capturar PAN en formularios propios: usar *Hosted Fields* / tokenización de la pasarela.
- No usar `bypassSecurityTrustHtml`. Scripts externos en `index.html` con SRI (`integrity`) y bajo CSP.
- Nada de CVV/PIN en `localStorage`/`sessionStorage`; PAN enmascarado (6 primeros y 4 últimos). Sin secretos en `environment.ts`. Sin `console.log` productivo.
