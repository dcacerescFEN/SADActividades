import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ActivitiesHome } from './activities-home';
import { Table } from '../shared/components/table';
import {
  activityVersion, day, dedicated, dedicatedDetail, dedicatedRow, envelope, expectNoLegacy, legacy, legacyRow,
  loadDay, occurrenceVersion, settle,
} from './activities-test-helpers';

/** Ruta de suspensión de una ocurrencia, con la categoría que fija el segmento. */
const suspensionUrl = (segment: 'teaching' | 'non-teaching', id = '7') =>
  `/api/activities/dedicated/${segment}/occurrences/${id}/suspension`;

const detailUrl = '/api/activities/dedicated/occurrences/7';
const listUrl = '/api/activities/dedicated';

describe('ActivitiesHome · suspensión de una ocurrencia', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  /** Pantalla dedicada con el día cargado y sus filas visibles en la agenda diaria. */
  async function dayWith(rows: object[] = [dedicatedRow]): Promise<{ fixture: ComponentFixture<ActivitiesHome>;
    view: HTMLElement }> {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, listUrl, rows);
    return { fixture, view };
  }

  /** Pulsa la acción de la fila indicada, que debe estar visible. */
  function action(view: HTMLElement, label: string): void {
    const button = view.querySelector(`[aria-label="${label}"]`) as HTMLButtonElement | null;
    expect(button, `la acción «${label}» debe existir`).not.toBeNull();
    button!.click();
  }

  /**
   * Abre la confirmación de la fila y responde la lectura del detalle que la respalda: la
   * categoría persistida elige la ruta y esas versiones son las que el cambio devuelve.
   */
  async function openPrompt(fixture: ComponentFixture<ActivitiesHome>, view: HTMLElement, label: string,
    detail: object = dedicatedDetail): Promise<void> {
    action(view, label);
    fixture.detectChanges();
    controller.expectOne(request => request.method === 'GET' && request.url === detailUrl)
      .flush(envelope(detail));
    await settle(fixture);
  }

  /** Confirma la suspensión abierta. */
  function confirm(fixture: ComponentFixture<ActivitiesHome>, view: HTMLElement): void {
    const button = view.querySelector('[data-action="confirm-suspension"]') as HTMLButtonElement | null;
    expect(button).not.toBeNull();
    button!.click();
    fixture.detectChanges();
  }

  /** Responde el refresco de la fecha afectada y la relectura del detalle posterior al cambio. */
  async function settleAfterChange(fixture: ComponentFixture<ActivitiesHome>, rows: object[],
    detail: object): Promise<void> {
    await settle(fixture);
    const refreshes = controller.match(request => request.method === 'GET' && request.url === listUrl);
    expect(refreshes.map(request => request.request.params.get('date'))).toEqual([day]);
    refreshes[0].flush(envelope(rows));
    await settle(fixture);
    controller.expectOne(detailUrl).flush(envelope(detail));
    await settle(fixture);
  }

  it('ofrece suspender o reactivar según el estado vigente de la fila', async () => {
    const { fixture, view } = await dayWith();

    expect(view.querySelector('[aria-label="Suspender Seminario"]')).not.toBeNull();
    expect(view.querySelector('[aria-label="Reactivar Seminario"]')).toBeNull();

    await loadDay(controller, fixture, listUrl, [{ ...dedicatedRow, suspended: true }]);
    expect(view.querySelector('[aria-label="Reactivar Seminario"]')).not.toBeNull();
    expect(view.querySelector('[aria-label="Suspender Seminario"]')).toBeNull();
    // La fila suspendida sigue visible y marcada, como hasta ahora.
    expect(view.querySelector('app-table')?.textContent).toContain('Seminario');
    expect(view.querySelector('app-table')?.textContent).toContain('Sí');
  });

  it('no ofrece la acción en filas sin clasificación verificada', async () => {
    const { fixture, view } = await dayWith([{ ...dedicatedRow, category: 'SIN_CLASIFICAR' }]);

    expect(view.querySelector('[aria-label="Suspender Seminario"]')).toBeNull();
    expect(view.querySelector('[aria-label="Reactivar Seminario"]')).toBeNull();
    expect(view.querySelector('[aria-label="Ver detalle de Seminario"]')).not.toBeNull();

    // Aun alcanzada la acción por fuera de la tabla, no se escribe nada: el detalle confirma
    // que la fila sigue sin clasificación y la confirmación no se abre.
    const table = fixture.debugElement.query(By.directive(Table)).componentInstance as Table;
    table.actionEvent.emit({ id: '7', actionKey: 'suspension' });
    fixture.detectChanges();
    controller.expectOne(detailUrl).flush(envelope({ ...dedicatedDetail,
      activity: { ...dedicatedRow, category: 'SIN_CLASIFICAR' } }));
    await settle(fixture);

    expect(view.querySelector('[data-suspension-dialog]')).toBeNull();
    controller.expectNone(request => request.method === 'POST' || request.url.includes('suspension'));
    expect(view.querySelector('[role="alert"]')?.textContent)
      .toContain('no tiene una clasificación verificada');
  });

  it('no ofrece la acción ni envía nada cuando las escrituras están deshabilitadas', async () => {
    const fixture = await dedicated(controller, 404);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, listUrl, [dedicatedRow]);

    expect(view.querySelector('[aria-label="Suspender Seminario"]')).toBeNull();

    // Aun alcanzada la acción por fuera de la tabla, no se escribe ni se lee el detalle.
    const table = fixture.debugElement.query(By.directive(Table)).componentInstance as Table;
    table.actionEvent.emit({ id: '7', actionKey: 'suspension' });
    await settle(fixture);

    expect(view.querySelector('[data-suspension-dialog]')).toBeNull();
    controller.expectNone(request => request.method === 'POST' || request.url.includes('suspension'));
    controller.expectNone(request => request.url === detailUrl);
    expectNoLegacy(controller);
  });

  it('no envía ningún cambio si el operador cancela la confirmación', async () => {
    const { fixture, view } = await dayWith();

    await openPrompt(fixture, view, 'Suspender Seminario');
    const dialog = view.querySelector('[data-suspension-dialog]');
    expect(dialog?.textContent).toContain('Seminario');
    expect(dialog?.textContent).toContain('02/05/2024');
    expect(dialog?.textContent).toContain('Solo cambia esa ocurrencia');

    (view.querySelector('[data-action="cancel-suspension"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    await settle(fixture);

    expect(view.querySelector('[data-suspension-dialog]')).toBeNull();
    controller.expectNone(request => request.method === 'POST' || request.url.includes('suspension'));
  });

  it('suspende por la ruta docente con las versiones de la ocurrencia y refresca su fecha una vez', async () => {
    const { fixture, view } = await dayWith();

    await openPrompt(fixture, view, 'Suspender Seminario');
    confirm(fixture, view);

    const post = controller.expectOne(request => request.method === 'POST');
    expect(post.request.url).toBe(suspensionUrl('teaching'));
    expect(post.request.body).toEqual({
      suspended: true, activityRowVersion: activityVersion, occurrenceRowVersion: occurrenceVersion,
    });
    expect(Object.keys(post.request.body as Record<string, unknown>)).not.toContain('category');
    post.flush(envelope({
      outcome: 'Updated',
      activity: { ...dedicatedDetail, activity: { ...dedicatedRow, suspended: true },
        activityRowVersion: 'nuevaActividad', occurrenceRowVersion: 'nuevaOcurrencia' },
    }));
    await settleAfterChange(fixture, [{ ...dedicatedRow, suspended: true }], {
      ...dedicatedDetail, activity: { ...dedicatedRow, suspended: true },
      activityRowVersion: 'nuevaActividad', occurrenceRowVersion: 'nuevaOcurrencia',
    });

    expect(view.querySelector('[data-suspension-dialog]')).toBeNull();
    expect(view.querySelector('[aria-label="Reactivar Seminario"]')).not.toBeNull();
    expectNoLegacy(controller);
  });

  it('reactiva por la ruta no docente cuando la categoría persistida es OTRO', async () => {
    const suspended = { ...dedicatedRow, category: 'OTRO', suspended: true };
    const { fixture, view } = await dayWith([suspended]);

    await openPrompt(fixture, view, 'Reactivar Seminario', { ...dedicatedDetail, activity: suspended });
    confirm(fixture, view);

    const post = controller.expectOne(request => request.method === 'POST');
    expect(post.request.url).toBe(suspensionUrl('non-teaching'));
    expect(post.request.body).toEqual({
      suspended: false, activityRowVersion: activityVersion, occurrenceRowVersion: occurrenceVersion,
    });
    post.flush(envelope({ outcome: 'Updated', activity: { ...dedicatedDetail, activity: dedicatedRow } }));
    await settleAfterChange(fixture, [dedicatedRow], { ...dedicatedDetail, activity: dedicatedRow });
    expectNoLegacy(controller);
  });

  it('la suspensión después de reactivar usa las versiones releídas', async () => {
    const suspended = { ...dedicatedRow, suspended: true };
    const refreshed = { activityRowVersion: 'cmVhY3RpdmFkYQ==', occurrenceRowVersion: 'cmVhY3RpdmFkYQ==' };
    const { fixture, view } = await dayWith([suspended]);

    await openPrompt(fixture, view, 'Reactivar Seminario', { ...dedicatedDetail, activity: suspended });
    confirm(fixture, view);
    controller.expectOne(request => request.method === 'POST').flush(envelope({
      outcome: 'Updated', activity: { ...dedicatedDetail, activity: dedicatedRow, ...refreshed },
    }));
    await settleAfterChange(fixture, [dedicatedRow],
      { ...dedicatedDetail, activity: dedicatedRow, ...refreshed });

    // La acción siguiente parte de las versiones que dejó la relectura, no de las primeras.
    await openPrompt(fixture, view, 'Suspender Seminario',
      { ...dedicatedDetail, activity: dedicatedRow, ...refreshed });
    confirm(fixture, view);

    const second = controller.expectOne(request => request.method === 'POST');
    expect(second.request.body).toEqual({
      suspended: true, activityRowVersion: refreshed.activityRowVersion,
      occurrenceRowVersion: refreshed.occurrenceRowVersion,
    });
    second.flush(envelope({ outcome: 'Updated', activity: { ...dedicatedDetail, activity: suspended } }));
    await settleAfterChange(fixture, [suspended], { ...dedicatedDetail, activity: suspended });
    expectNoLegacy(controller);
  });

  it('pide recargar la actividad cuando el cambio responde 409 y no reintenta solo', async () => {
    const { fixture, view } = await dayWith();

    await openPrompt(fixture, view, 'Suspender Seminario');
    confirm(fixture, view);
    controller.expectOne(request => request.method === 'POST').flush(
      { title: 'La actividad cambió desde su lectura; vuelva a cargarla antes de cambiar la suspensión.' },
      { status: 409, statusText: 'Conflict' },
    );
    await settle(fixture);

    expect(view.querySelector('[role="alert"]')?.textContent).toContain('Volvé a cargarla');
    expect(view.textContent).not.toContain('vuelva a cargarla');
    expect(view.querySelector('[data-suspension-dialog]')).toBeNull();
    // Ningún reintento automático, ninguna lista refrescada y ninguna versión obsoleta conservada.
    controller.expectNone(request => request.method === 'POST');
    controller.expectNone(request => request.url === listUrl);

    // Un nuevo intento vuelve a leer el detalle y envía sus versiones, no las rechazadas.
    await openPrompt(fixture, view, 'Suspender Seminario', {
      ...dedicatedDetail, activityRowVersion: 'ZGVzcHVlcw==', occurrenceRowVersion: 'ZGVzcHVlcw==',
    });
    confirm(fixture, view);
    const retry = controller.expectOne(request => request.method === 'POST');
    expect(retry.request.body).toEqual({
      suspended: true, activityRowVersion: 'ZGVzcHVlcw==', occurrenceRowVersion: 'ZGVzcHVlcw==',
    });
    retry.flush(envelope({ outcome: 'Updated', activity: { ...dedicatedDetail,
      activity: { ...dedicatedRow, suspended: true } } }));
    await settleAfterChange(fixture, [{ ...dedicatedRow, suspended: true }],
      { ...dedicatedDetail, activity: { ...dedicatedRow, suspended: true } });
  });

  it('avisa que no hubo cambio cuando el estado ya era el vigente', async () => {
    const { fixture, view } = await dayWith();

    await openPrompt(fixture, view, 'Suspender Seminario');
    confirm(fixture, view);
    controller.expectOne(request => request.method === 'POST')
      .flush(envelope({ outcome: 'Unchanged', activity: null }));
    await settleAfterChange(fixture, [dedicatedRow], dedicatedDetail);

    expect(view.querySelector('[data-suspension-notice]')?.textContent)
      .toContain('no se registró ningún cambio');
  });

  it('muestra mensajes sanitizados para 403, 404, 400 y 503', async () => {
    const cases = [
      { status: 403, statusText: 'Forbidden', server: 'La categoría persistida de la actividad no corresponde',
        expected: 'No tienes permiso para cambiar la suspensión' },
      { status: 404, statusText: 'Not Found', server: 'Ocurrencia inexistente',
        expected: 'La actividad ya no existe o fue eliminada.' },
      { status: 400, statusText: 'Bad Request', server: 'La versión de la actividad enviada no es válida.',
        expected: 'La solicitud de suspensión no es válida' },
      { status: 503, statusText: 'Service Unavailable', server: 'sql interno del servidor',
        expected: 'No fue posible cambiar la suspensión de la actividad' },
    ];
    const { fixture, view } = await dayWith();

    for (const current of cases) {
      await openPrompt(fixture, view, 'Suspender Seminario');
      confirm(fixture, view);
      controller.expectOne(request => request.method === 'POST').flush({ title: current.server },
        { status: current.status, statusText: current.statusText });
      await settle(fixture);

      expect(view.querySelector('[role="alert"]')?.textContent).toContain(current.expected);
      expect(view.textContent).not.toContain(current.server);
      expect(view.querySelector('[data-suspension-dialog]')).toBeNull();
    }
  });

  it('no agrega nada al modo legado de solo lectura', async () => {
    const fixture = await legacy(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities', [legacyRow]);

    expect(view.querySelector('[aria-label="Suspender Seminario"]')).toBeNull();
    expect(view.querySelector('[aria-label="Reactivar Seminario"]')).toBeNull();

    const table = fixture.debugElement.query(By.directive(Table)).componentInstance as Table;
    table.actionEvent.emit({ id: 7, actionKey: 'suspension' });
    await settle(fixture);

    expect(view.querySelector('[data-suspension-dialog]')).toBeNull();
    controller.expectNone(request => request.method === 'POST' || request.url.includes('suspension'));
    controller.expectNone(request => request.url === detailUrl);
    expectNoLegacy(controller);
  });
});
