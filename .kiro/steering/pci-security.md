---
inclusion: always
---

# Seguridad y Cumplimiento PCI DSS v4.0 (Transversal)

Aplica obligatoriamente a Backend, Frontend y Bases de Datos. Fuente: `docs/ingenieria-estandares-corp.md` sección 6. El incumplimiento invalida el paso a producción.

## 1. Protección de datos de tarjeta (Req. 3)
- **Nunca** almacenar CVV / CVC / CID, banda magnética o PIN (SAD) en bases de datos, logs, variables globales ni en `localStorage` / `sessionStorage`.
- **Enmascarar el PAN** en respuestas de API, vistas Angular y columnas SQL de auditoría: solo primeros 6 y últimos 4 dígitos (`453201******8899`).
- Si el negocio aprueba persistir un PAN:
  - Cifrado **AES-256** con llaves gestionadas externamente en **KMS corporativo / HSM**, más cifrado TDE.
  - Hash indexable (`HMAC-SHA256` con *salt*) para búsquedas sin descifrar la tabla.

## 2. Frontend (Req. 6.4.3 y 11.6.1)
- Prohibido manejar PAN en formularios propios. La captura de tarjetas se delega a iframes de la pasarela certificada (*Hosted Fields* / tokenización directa) para quedar fuera del alcance SAQ-D.
- Prohibido `bypassSecurityTrustHtml`. Todo contenido dinámico lo sanitiza el framework (XSS).
- Todo script externo en `index.html` lleva **SRI** (atributo `integrity`), está inventariado y cubierto por una **Content Security Policy (CSP)** estricta.

## 3. Secretos, criptografía y logs (Req. 3, 4 y 10)
- **Cero secretos en código o frontend:** prohibido guardar credenciales, cadenas de conexión, tokens o API keys en `.cs`, `.ts`, `.sql`, `appsettings.json` o `environment.ts`.
- En producción, inyectar secretos en runtime desde un gestor centralizado (HashiCorp Vault, Key Vault corporativo, secretos del orquestador) o variables de entorno seguras inyectadas por pipeline/contenedor. En .NET se consumen solo vía `IConfiguration` y `IOptions<T>`.
- En desarrollo local usar `dotnet user-secrets`.
- **Cifrado en tránsito:** TLS 1.2 o superior entre servicios, bases de datos y APIs externas. Prohibido deshabilitar la validación de certificados SSL/TLS (por ejemplo en `HttpClientHandler`).
- **Logs:** prohibido `Console.WriteLine` (C#) y `console.log` (Angular) en código productivo.
  - Usar logs estructurados (`ILogger<T>`) con un `CorrelationId` único por ejecución.
  - Nunca imprimir objetos completos que contengan datos de tarjeta o PII.
