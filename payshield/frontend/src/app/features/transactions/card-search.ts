/**
 * Interpreta el texto del buscador de tarjeta sin aceptar nunca un PAN completo.
 * Acepta un PAN enmascarado (453201******8899) o un PanHash HMAC-SHA256 (64 hex).
 */
export type CardSearch =
  | { readonly kind: 'none' }
  | { readonly kind: 'maskedPan'; readonly value: string }
  | { readonly kind: 'panHash'; readonly value: string }
  /** sensitive = el texto parecía un PAN completo y debe borrarse del campo. */
  | { readonly kind: 'rejected'; readonly reason: string; readonly sensitive: boolean };

const MASKED_PAN = /^\d{6}\*{4,9}\d{4}$/;
const PAN_HASH = /^[0-9a-fA-F]{64}$/;
const LOOKS_LIKE_FULL_PAN = /^\d{13,19}$/;

export function parseCardSearch(raw: string): CardSearch {
  const text = raw.trim();
  if (text === '') {
    return { kind: 'none' };
  }
  if (LOOKS_LIKE_FULL_PAN.test(text.replace(/[\s-]/g, ''))) {
    return {
      kind: 'rejected',
      reason: 'No ingrese el número de tarjeta completo. Use el PAN enmascarado o el PanHash.',
      sensitive: true,
    };
  }
  if (MASKED_PAN.test(text)) {
    return { kind: 'maskedPan', value: text };
  }
  if (PAN_HASH.test(text)) {
    return { kind: 'panHash', value: text.toLowerCase() };
  }
  return { kind: 'rejected', reason: 'Formato no válido. Ejemplo: 453201******8899.', sensitive: false };
}
