import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ActivitiesHome } from './activities-home';
import {
  activityVersion, day, dedicated, dedicatedDetail, dedicatedRow, envelope, expectNoLegacy, loadDay,
  occurrenceVersion, open, probe, settle, submit,
} from './activities-test-helpers';

/**
 * Sondas de la revisión independiente de T5 (S1). Cada prueba está marcada con su estado
 * antes de las correcciones: `FALLABA` reproduce un hallazgo del verificador y `PASABA`
 * fija el comportamiento que las correcciones no deben romper.
 */

/** Fecha nueva de la edición de las sondas (b) y (c). */
const movedDay = '2024-05-09';

describe('verificación de la pantalla de actividades', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  /** Abre la edición de la fila indicada y responde con el detalle recibido. */
  async function openEdit(controllerRef: HttpTestingController, fixture: ComponentFixture<ActivitiesHome>,
    detail: object, label = 'Editar Seminario'): Promise<void> {
    (fixture.nativeElement.querySelector(`[aria-label="${label}"]`) as HTMLButtonElement).click();
    controllerRef.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope(detail));
    await settle(fixture);
  }

  /**
   * (a) PASABA antes del arreglo: una sonda de origen dedicada que falla deja la pantalla
   * sin origen, no consulta el legado y no emite ninguna lectura de lista.
   */
  it('(a) una sonda dedicada con 503 no consulta el legado ni emite lecturas de lista', async () => {
    const fixture = open();
    probe(controller, fixture, 503);
    await settle(fixture);
    const view = fixture.nativeElement as HTMLElement;

    // Consultar con el origen sin determinar no debe emitir ninguna petición de lista.
    expect(view.querySelector('[data-action="create"]')).toBeNull();
    expect(view.querySelector('[role="alert"]')?.textContent)
      .toContain('No fue posible determinar el origen de datos de las actividades.');
    expect(view.textContent).not.toContain('catálogo de pruebas');
    submit(fixture, 'filters');
    await settle(fixture);
    controller.expectNone(() => true);
    expectNoLegacy(controller);
  });

  /**
   * (b) FALLABA antes del arreglo: al cambiar la fecha, el día que el operador está mirando
   * quedaba con la fila obsoleta porque solo se refrescaba la fecha nueva.
   */
  it('(b) un cambio de fecha en la edición refresca el día visible y la fecha nueva', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', [dedicatedRow]);
    await openEdit(controller, fixture, dedicatedDetail);

    fixture.componentInstance.activityForm.patchValue({ date: movedDay });
    fixture.detectChanges();
    submit(fixture, 'activity');
    controller.expectOne(item => item.method === 'PUT'
      && item.url === '/api/activities/dedicated/teaching/occurrences/7').flush(envelope({
      ...dedicatedDetail, activity: { ...dedicatedRow, date: '09/05/2024' } }));
    await settle(fixture);

    // El día visible deja de tener la fila y la fecha nueva la recibe.
    const refreshes = controller.match(item => item.url === '/api/activities/dedicated');
    expect(refreshes.map(item => item.request.params.get('date')).sort()).toEqual([day, movedDay]);
    refreshes.find(item => item.request.params.get('date') === day)!.flush(envelope([]));
    refreshes.find(item => item.request.params.get('date') === movedDay)!
      .flush(envelope([{ ...dedicatedRow, date: '09/05/2024' }]));
    await settle(fixture);
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope({
      ...dedicatedDetail, activity: { ...dedicatedRow, date: '09/05/2024' } }));
    await settle(fixture);

    expect(view.textContent).toContain('No hay actividades para este día.');
    expect(view.querySelector('app-table')).toBeNull();
  });

  /**
   * (c) PASABA antes del arreglo: la segunda edición toma las versiones de su propio
   * detalle, no las de la edición anterior.
   */
  it('(c) la segunda edición toma las versiones de su propio detalle', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', [dedicatedRow]);
    await openEdit(controller, fixture, dedicatedDetail);

    submit(fixture, 'activity');
    controller.expectOne(item => item.method === 'PUT'
      && item.url === '/api/activities/dedicated/teaching/occurrences/7').flush(envelope({
      ...dedicatedDetail, activityRowVersion: 'c2VndW5kYQ==', occurrenceRowVersion: 'c2VndW5kYQ==' }));
    await settle(fixture);
    controller.expectOne(item => item.url === '/api/activities/dedicated').flush(envelope([dedicatedRow]));
    await settle(fixture);
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope({
      ...dedicatedDetail, activityRowVersion: 'c2VndW5kYQ==', occurrenceRowVersion: 'c2VndW5kYQ==' }));
    await settle(fixture);

    // La segunda edición vuelve a leer su detalle y envía esas versiones.
    (view.querySelector('[aria-label="Editar Seminario"]') as HTMLButtonElement).click();
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope({
      ...dedicatedDetail, activityRowVersion: 'dGVyY2VyYQ==', occurrenceRowVersion: 'dGVyY2VyYQ==' }));
    await settle(fixture);
    submit(fixture, 'activity');
    const second = controller.expectOne(item => item.method === 'PUT'
      && item.url === '/api/activities/dedicated/teaching/occurrences/7');
    expect(second.request.body).toMatchObject({
      activityRowVersion: 'dGVyY2VyYQ==', occurrenceRowVersion: 'dGVyY2VyYQ==',
    });
    expect(second.request.body).not.toMatchObject({ activityRowVersion: activityVersion,
      occurrenceRowVersion: occurrenceVersion });
    second.flush(envelope(dedicatedDetail));
    await settle(fixture);
    controller.expectOne(item => item.url === '/api/activities/dedicated').flush(envelope([dedicatedRow]));
    await settle(fixture);
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope(dedicatedDetail));
    await settle(fixture);
    expectNoLegacy(controller);
  });

  /**
   * (d) PASABA antes del arreglo: un 403 y un 503 conservan lo ingresado y muestran un
   * mensaje sanitizado que nunca repite el texto del servidor.
   */
  it('(d) un 403 y un 503 conservan lo ingresado y no filtran texto del servidor', async () => {
    const cases = [
      { status: 403, statusText: 'Forbidden', expected: 'No tienes permiso para editar actividades' },
      { status: 503, statusText: 'Service Unavailable', expected: 'No fue posible guardar la actividad' },
    ];
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', [dedicatedRow]);

    for (const current of cases) {
      await openEdit(controller, fixture, dedicatedDetail);
      fixture.componentInstance.activityForm.patchValue({ title: 'Título propio' });
      fixture.detectChanges();
      submit(fixture, 'activity');
      controller.expectOne(item => item.method === 'PUT')
        .flush({ title: 'sql interno del servidor' },
          { status: current.status, statusText: current.statusText });
      await settle(fixture);

      expect(view.querySelector('form[data-form="activity"]')).not.toBeNull();
      expect((view.querySelector('#activity-form-title') as HTMLInputElement).value).toBe('Título propio');
      expect(view.querySelector('[data-form-error]')?.textContent).toContain(current.expected);
      expect(view.textContent).not.toContain('sql interno del servidor');
      (view.querySelector('[data-action="cancel"]') as HTMLButtonElement).click();
      fixture.detectChanges();
    }
    expectNoLegacy(controller);
  });
});
