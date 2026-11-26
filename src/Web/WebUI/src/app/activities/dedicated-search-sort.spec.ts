import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ActivitiesHome } from './activities-home';
import { SEARCH_DEBOUNCE_MS } from './activity-search-sort';
import {
  day, dedicated, dedicatedRow, envelope, expectNoLegacy, legacy, legacyRow, loadDay, settle, submit,
} from './activities-test-helpers';

/**
 * T1 · S1 — la búsqueda y el ordenamiento del modo dedicado se resuelven en el cliente sobre
 * las filas ya cargadas: nunca emiten peticiones adicionales ni cambian el contrato.
 */
describe('búsqueda y ordenamiento del modo dedicado', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  /** Tres filas con acentos, dos horas de inicio iguales y dos tipos repetidos. */
  const rows = [
    { ...dedicatedRow, id: '1', title: 'Física Aplicada', type: 'CLASE', category: 'DOCENCIA', course: 'ICI',
      section: '1', start: '09:00', end: '10:00', rooms: 'Sala 1' },
    { ...dedicatedRow, id: '2', title: 'Análisis Numérico', type: 'SEMINARIO', category: 'OTRO', course: 'MAT',
      section: '2', start: '09:00', end: '11:00', rooms: 'Laboratorio 3' },
    { ...dedicatedRow, id: '3', title: 'Taller de Redes', type: 'CLASE', category: 'OTRO', course: 'RED',
      section: '3', start: '08:00', end: '12:00', rooms: 'Sala 2' },
  ];

  /** Escribe en el cuadro de búsqueda como lo haría el operador. */
  function type(fixture: ComponentFixture<ActivitiesHome>, term: string): void {
    const input = fixture.nativeElement.querySelector('#activity-search') as HTMLInputElement;
    input.value = term;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  /** Espera el retardo de la búsqueda y deja correr la detección de cambios. */
  async function debounced(fixture: ComponentFixture<ActivitiesHome>): Promise<void> {
    await new Promise<void>(resolve => { setTimeout(() => resolve(), SEARCH_DEBOUNCE_MS + 120); });
    fixture.detectChanges();
  }

  /** Consulta la semana de la fecha de prueba y responde cada día con las filas recibidas. */
  async function loadWeek(fixture: ComponentFixture<ActivitiesHome>,
    rowsByDate: Record<string, object[]>): Promise<void> {
    fixture.componentInstance.form.patchValue({ date: day });
    submit(fixture, 'filters');
    const requests = controller.match(request => request.url === '/api/activities/dedicated');
    expect(requests).toHaveLength(7);
    for (const request of requests) {
      request.flush(envelope(rowsByDate[request.request.params.get('date') ?? ''] ?? []));
    }
    await settle(fixture);
  }

  /** Títulos de las filas de la tabla del día, en el orden en que se renderizaron. */
  function titles(fixture: ComponentFixture<ActivitiesHome>): (string | undefined)[] {
    const view = fixture.nativeElement as HTMLElement;
    return Array.from(view.querySelectorAll('app-table tbody tr'))
      .map(row => row.querySelector('td')?.textContent?.trim());
  }

  /** Cambia la clave de ordenamiento desde el selector de la pantalla. */
  function sortBy(fixture: ComponentFixture<ActivitiesHome>, key: string): void {
    fixture.componentInstance.viewForm.controls.sort.setValue(key as 'start');
    fixture.detectChanges();
  }

  /** Invierte el sentido del ordenamiento con el botón de la pantalla. */
  function toggleDirection(fixture: ComponentFixture<ActivitiesHome>): void {
    (fixture.nativeElement.querySelector('[data-action="sort-direction"]') as HTMLButtonElement).click();
    fixture.detectChanges();
  }

  it('busca sin distinguir acentos ni mayúsculas en los campos de la fila dedicada', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', rows);

    type(fixture, 'fisica');
    await debounced(fixture);
    expect(titles(fixture)).toEqual(['Física Aplicada']);

    // Sin acento y en mayúsculas en el título.
    type(fixture, 'ANALISIS NUMERICO');
    await debounced(fixture);
    expect(titles(fixture)).toEqual(['Análisis Numérico']);

    // La coincidencia también alcanza curso, sección, tipo, categoría y ubicación.
    type(fixture, 'MAT');
    await debounced(fixture);
    expect(titles(fixture)).toEqual(['Análisis Numérico']);
    type(fixture, 'laboratorio');
    await debounced(fixture);
    expect(titles(fixture)).toEqual(['Análisis Numérico']);
    type(fixture, 'seminario');
    await debounced(fixture);
    expect(titles(fixture)).toEqual(['Análisis Numérico']);

    // El contador conserva las dos lecturas: lo cargado y lo que coincide.
    expect(view.querySelector('[data-counters]')?.textContent).toContain('Total: 3');
    expect(view.querySelector('[data-counters]')?.textContent).toContain('Coincidencias: 1');
    expect(view.querySelector('[data-match-status]')?.textContent).toContain('Mostrando 1 de 3');
    expectNoLegacy(controller);
  });

  it('busca también en las tarjetas de la semana y conserva el total cargado', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadWeek(fixture, {
      '2024-04-29': [],
      '2024-04-30': [rows[0]],
      '2024-05-01': [],
      '2024-05-02': [rows[1]],
      '2024-05-03': [rows[2]],
      '2024-05-04': [],
      '2024-05-05': [],
    });
    expect(view.querySelectorAll('time[datetime]')).toHaveLength(7);
    expect(view.textContent).toContain('Total: 3');

    type(fixture, 'taller');
    await debounced(fixture);

    // Solo la tarjeta del día coincidente conserva su fila.
    const articles = Array.from(view.querySelectorAll('article.week-day'));
    expect(articles.map(article => article.textContent?.includes('Taller de Redes')))
      .toEqual([false, false, false, false, true, false, false]);
    expect(articles.map(article => article.textContent?.includes('Física Aplicada')).some(Boolean)).toBe(false);
    expect(view.querySelector('[data-counters]')?.textContent).toContain('Total: 3');
    expect(view.querySelector('[data-counters]')?.textContent).toContain('Coincidencias: 1');
    expectNoLegacy(controller);
  });

  it('ordena por hora de inicio por defecto y de forma estable en ambos sentidos', async () => {
    const fixture = await dedicated(controller);
    await loadDay(controller, fixture, '/api/activities/dedicated', rows);

    // Por defecto: hora de inicio ascendente; las horas iguales conservan el orden de carga.
    expect(titles(fixture)).toEqual(['Taller de Redes', 'Física Aplicada', 'Análisis Numérico']);

    sortBy(fixture, 'title');
    expect(titles(fixture)).toEqual(['Análisis Numérico', 'Física Aplicada', 'Taller de Redes']);

    toggleDirection(fixture);
    expect(titles(fixture)).toEqual(['Taller de Redes', 'Física Aplicada', 'Análisis Numérico']);
    expect((fixture.nativeElement as HTMLElement).querySelector('[data-action="sort-direction"]')
      ?.getAttribute('aria-label')).toContain('descendente');

    // Con claves iguales el sentido descendente no invierte el orden de las filas empatadas.
    sortBy(fixture, 'type');
    expect(titles(fixture)).toEqual(['Análisis Numérico', 'Física Aplicada', 'Taller de Redes']);

    toggleDirection(fixture);
    expect(titles(fixture)).toEqual(['Física Aplicada', 'Taller de Redes', 'Análisis Numérico']);
    expect((fixture.nativeElement as HTMLElement).querySelector('[data-action="sort-direction"]')
      ?.getAttribute('aria-label')).toContain('ascendente');
    expectNoLegacy(controller);
  });

  it('descarta la búsqueda al cambiar los filtros y no revive filas de una consulta superada', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', rows);

    // Una búsqueda cuya ráfaga todavía no se aplicó no puede sobrevivir al cambio de filtros.
    type(fixture, 'fisica');
    fixture.componentInstance.form.controls.category.setValue('1');
    submit(fixture, 'filters');
    const superseded = controller.expectOne(request => request.url === '/api/activities/dedicated');

    fixture.componentInstance.form.controls.category.setValue('0');
    submit(fixture, 'filters');
    expect(superseded.cancelled).toBe(true);
    const current = controller.expectOne(request => request.url === '/api/activities/dedicated');
    expect(current.request.params.get('category')).toBe('0');
    current.flush(envelope(rows));
    await settle(fixture);
    await debounced(fixture);

    expect((view.querySelector('#activity-search') as HTMLInputElement).value).toBe('');
    expect(titles(fixture)).toEqual(['Taller de Redes', 'Física Aplicada', 'Análisis Numérico']);
    expect(view.querySelector('[data-counters]')?.textContent).toContain('Coincidencias: 3');
    // Solo las dos consultas pedidas por el operador, ninguna por la búsqueda.
    expect(controller.match(() => true)).toHaveLength(0);
    expectNoLegacy(controller);
  });

  it('distingue una búsqueda sin coincidencias de un día sin actividades', async () => {
    const fixture = await dedicated(controller);
    const filtered = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', rows);

    type(fixture, 'inexistente');
    await debounced(fixture);
    expect(filtered.textContent).toContain('Ninguna actividad coincide con la búsqueda.');
    expect(filtered.textContent).not.toContain('No hay actividades para este día.');
    expect(filtered.querySelector('app-table')).toBeNull();
    expect(filtered.querySelector('[data-counters]')?.textContent)
      .toContain('Total: 3 · Coincidencias: 0');

    // Un día efectivamente vacío conserva su propio mensaje, incluso con búsqueda activa.
    const empty = await dedicated(controller);
    const emptyView = empty.nativeElement as HTMLElement;
    await loadDay(controller, empty, '/api/activities/dedicated', []);
    expect(emptyView.textContent).toContain('No hay actividades para este día.');
    type(empty, 'cualquier cosa');
    await debounced(empty);
    expect(emptyView.textContent).toContain('No hay actividades para este día.');
    expect(emptyView.textContent).not.toContain('Ninguna actividad coincide con la búsqueda.');
  });

  it('no emite peticiones adicionales al buscar ni al ordenar', async () => {
    const fixture = await dedicated(controller);
    await loadDay(controller, fixture, '/api/activities/dedicated', rows);
    expect(controller.match(() => true)).toHaveLength(0);

    type(fixture, 'fisica');
    await debounced(fixture);
    expect(controller.match(() => true)).toHaveLength(0);

    sortBy(fixture, 'end');
    toggleDirection(fixture);
    sortBy(fixture, 'course');
    await settle(fixture);
    expect(controller.match(() => true)).toHaveLength(0);

    // Un término vacío deja de filtrar sin emitir peticiones ni perder el orden elegido.
    type(fixture, '');
    await debounced(fixture);
    expect(titles(fixture)).toEqual(['Taller de Redes', 'Análisis Numérico', 'Física Aplicada']);
    expect(controller.match(() => true)).toHaveLength(0);
    expectNoLegacy(controller);
  });

  it('el modo legado conserva su comportamiento sin controles de búsqueda ni orden', async () => {
    const fixture = await legacy(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities',
      [legacyRow, { ...legacyRow, id: 8, title: 'Segunda actividad' }]);

    // Sin controles nuevos y con el orden que devolvió el servidor.
    expect(view.querySelector('#activity-search')).toBeNull();
    expect(view.querySelector('[data-action="sort-direction"]')).toBeNull();
    expect(view.querySelector('[data-match-status]')).toBeNull();
    expect(titles(fixture)).toEqual(['Seminario', 'Segunda actividad']);
    expect(view.querySelector('[data-counters]')?.textContent).toContain('Total: 2');
    expect(view.textContent).not.toContain('Coincidencias');
    controller.expectNone(request => request.url === '/api/activities/dedicated');
  });
});
