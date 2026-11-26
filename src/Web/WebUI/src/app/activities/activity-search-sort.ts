/**
 * Búsqueda y ordenamiento del modo dedicado: se resuelven en el cliente sobre las filas ya
 * cargadas del día o de la semana, sin peticiones nuevas ni cambios de contrato.
 */

/** Campos de la fila necesarios para buscar y ordenar; el profesor no participa. */
export interface SearchableActivity {
  title: string;
  type: string;
  category: string;
  course?: string | null;
  section?: string | null;
  rooms?: string | null;
  start?: string | null;
  end?: string | null;
}

/** Claves de ordenamiento de las columnas visibles del modo dedicado. */
export type ActivitySortKey = 'start' | 'title' | 'type' | 'category' | 'course' | 'end';

export type ActivitySortDirection = 'asc' | 'desc';

/** Retardo de la búsqueda: una sola aplicación por ráfaga de teclas. */
export const SEARCH_DEBOUNCE_MS = 200;

/** Campos en los que busca el operador dentro de la fila dedicada. */
const SEARCH_FIELDS = ['title', 'type', 'course', 'section', 'category', 'rooms'] as const;

/** Normaliza un texto para comparar sin acentos ni mayúsculas. */
export function normalizeText(value: string | null | undefined): string {
  return (value ?? '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();
}

/** Indica si la fila coincide con el término; un término vacío no filtra ninguna fila. */
export function matchesTerm(row: SearchableActivity, term: string): boolean {
  const needle = normalizeText(term);
  if (!needle) return true;
  return SEARCH_FIELDS.some(field => normalizeText(row[field]).includes(needle));
}

/** Devuelve las filas que coinciden con el término, conservando su orden original. */
export function filterActivities<T extends SearchableActivity>(rows: readonly T[], term: string): readonly T[] {
  if (!normalizeText(term)) return rows;
  return rows.filter(row => matchesTerm(row, term));
}

/** Valor comparable de la fila para la clave elegida. */
function sortValue(row: SearchableActivity, key: ActivitySortKey): string {
  return normalizeText(row[key]);
}

/**
 * Ordena de forma estable: el índice original desempata antes de aplicar el sentido, así que
 * las filas con la misma clave conservan su orden de carga tanto al ascender como al descender.
 */
export function sortActivities<T extends SearchableActivity>(rows: readonly T[], key: ActivitySortKey,
  direction: ActivitySortDirection): readonly T[] {
  const factor = direction === 'desc' ? -1 : 1;
  return rows
    .map((row, index) => ({ row, index, value: sortValue(row, key) }))
    .sort((left, right) => left.value === right.value
      ? left.index - right.index
      : (left.value < right.value ? -1 : 1) * factor)
    .map(item => item.row);
}
