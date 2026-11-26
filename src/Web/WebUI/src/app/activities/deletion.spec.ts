import { provideHttpClient, type HttpRequest } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, type TestRequest } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ActivitiesHome } from './activities-home';
import { Table } from '../shared/components/table';
import {
  activityVersion, day, dedicated, dedicatedDetail, dedicatedRow, envelope, expectNoLegacy, legacy, legacyRow,
  loadDay, occurrenceVersion, settle, submit,
} from './activities-test-helpers';

/** Ruta de baja de una ocurrencia; el segmento lo fija la categoría persistida. */
const deletionUrl = (segment: 'teaching' | 'non-teaching', id = '7') =>
  `/api/activities/dedicated/${segment}/occurrences/${id}`;

const detailUrl = '/api/activities/dedicated/occurrences/7';
const listUrl = '/api/activities/dedicated';

/** Peticiones de baja: el método es lo único que distingue la ruta del detalle. */
const isDeletion = (request: { method: string }) => request.method === 'DELETE';

/**
 * Consulta tal como viaja en la URL de la baja: se lee del texto enviado y no de `params`, que
 * solo existe cuando la petición se arma con el objeto `params` de Angular.
 */
function query(request: HttpRequest<unknown>): URLSearchParams {
  return new URLSearchParams(request.url.split('?')[1] ?? '');
}

describe('ActivitiesHome · baja lógica de una ocurrencia', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  /** Pantalla dedicada con el día cargado y sus filas visibles en la agenda diaria. */
  async function dayWith(rows: object[] = [dedicatedRow], writes = 400): Promise<{
    fixture: ComponentFixture<ActivitiesHome>; view: HTMLElement }> {
    const fixture = await dedicated(controller, writes);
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
   * Abre la confirmación de baja y responde la lectura del detalle que la respalda: la categoría
   * persistida elige la ruta y esas versiones son las que la baja devuelve como consulta.
   */
  async function openPrompt(fixture: ComponentFixture<ActivitiesHome>, view: HTMLElement,
    detail: object = dedicatedDetail, id = '7'): Promise<void> {
    action(view, 'Eliminar Seminario');
    fixture.detectChanges();
    controller.expectOne(request => request.method === 'GET' && request.url.includes(`/occurrences/${id}`))
      .flush(envelope(detail));
    await settle(fixture);
  }

  /** Confirma la baja abierta. */
  function confirm(fixture: ComponentFixture<ActivitiesHome>, view: HTMLElement): void {
    const button = view.querySelector('[data-action="confirm-deletion"]') as HTMLButtonElement | null;
    expect(button).not.toBeNull();
    button!.click();
    fixture.detectChanges();
  }

  /** Retira de la cola las consultas de la lista cargada, para responder el refresco pedido. */
  function takeRefresh(): TestRequest[] {
    return controller.match(request => request.method === 'GET' && request.url === listUrl);
  }

  it('ofrece la baja como acción de fila con ícono, tooltip y etiqueta accesible', async () => {
    const { view } = await dayWith();

    const button = view.querySelector('[aria-label="Eliminar Seminario"]') as HTMLButtonElement | null;
    expect(button).not.toBeNull();
    expect(button!.getAttribute('title')).toBe('Eliminar Seminario');
    // Solo ícono, sin texto visible en la celda.
    expect(button!.textContent?.trim()).toBe('');
    expect(button!.querySelector('i.bi-trash')).not.toBeNull();
  });

  it('mantiene las acciones anteriores junto a la baja', async () => {
    const { view } = await dayWith();

    // PRESERVE: la baja se suma a las acciones ya existentes sin desplazar ninguna.
    expect(view.querySelector('[aria-label="Ver detalle de Seminario"]')).not.toBeNull();
    expect(view.querySelector('[aria-label="Editar Seminario"]')).not.toBeNull();
    expect(view.querySelector('[aria-label="Suspender Seminario"]')).not.toBeNull();
    expect(view.querySelector('[aria-label="Eliminar Seminario"]')).not.toBeNull();
  });

  it('no ofrece la baja en una fila sin clasificación verificada', async () => {
    const { fixture, view } = await dayWith([{ ...dedicatedRow, category: 'SIN_CLASIFICAR' }]);

    expect(view.querySelector('[aria-label="Eliminar Seminario"]')).toBeNull();
    expect(view.querySelector('[aria-label="Ver detalle de Seminario"]')).not.toBeNull();

    // Aun alcanzada la acción por fuera de la tabla, no se escribe nada: el detalle confirma
    // que la fila sigue sin clasificación y la confirmación no se abre.
    const table = fixture.debugElement.query(By.directive(Table)).componentInstance as Table;
    table.actionEvent.emit({ id: '7', actionKey: 'deletion' });
    fixture.detectChanges();
    controller.expectOne(detailUrl).flush(envelope({ ...dedicatedDetail,
      activity: { ...dedicatedRow, category: 'SIN_CLASIFICAR' } }));
    await settle(fixture);

    expect(view.querySelector('[data-deletion-dialog]')).toBeNull();
    controller.expectNone(isDeletion);
    expect(view.querySelector('[role="alert"]')?.textContent)
      .toContain('no tiene una clasificación verificada');
  });

  it('no ofrece la baja ni envía nada cuando las escrituras están deshabilitadas', async () => {
    const { fixture, view } = await dayWith([dedicatedRow], 404);

    expect(view.querySelector('[aria-label="Eliminar Seminario"]')).toBeNull();

    const table = fixture.debugElement.query(By.directive(Table)).componentInstance as Table;
    table.actionEvent.emit({ id: '7', actionKey: 'deletion' });
    await settle(fixture);

    expect(view.querySelector('[data-deletion-dialog]')).toBeNull();
    controller.expectNone(isDeletion);
    controller.expectNone(request => request.url === detailUrl);
    expectNoLegacy(controller);
  });

  it('no envía ninguna baja si el operador cancela la confirmación', async () => {
    const { fixture, view } = await dayWith();

    await openPrompt(fixture, view);
    const dialog = view.querySelector('[data-deletion-dialog]');
    expect(dialog?.textContent).toContain('Seminario');
    expect(dialog?.textContent).toContain('02/05/2024');
    expect(dialog?.textContent).toContain('09:00');
    expect(dialog?.textContent).toContain('10:00');
    // La confirmación explica el alcance y la conservación de los datos.
    expect(dialog?.textContent).toContain('Solo se da de baja esa ocurrencia');
    expect(dialog?.textContent).toContain('auditoría');
    expect(dialog?.textContent).toContain('el resto de la serie semanal no se modifica');

    (view.querySelector('[data-action="cancel-deletion"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    await settle(fixture);

    expect(view.querySelector('[data-deletion-dialog]')).toBeNull();
    controller.expectNone(isDeletion);
    controller.expectNone(request => request.method === 'GET' && request.url === listUrl);
  });

  it('da de baja por la ruta docente con las dos versiones escapadas y refresca solo la fecha', async () => {
    const { fixture, view } = await dayWith();

    await openPrompt(fixture, view);
    confirm(fixture, view);

    const request = controller.expectOne(isDeletion);
    expect(request.request.method).toBe('DELETE');
    expect(request.request.urlWithParams).toBe(
      `${deletionUrl('teaching')}?activityRowVersion=YWN0aXZpdHkx&occurrenceRowVersion=b2NjdXJyZW5jZTE%3D`);
    // El base64 llega al servidor con sus dos versiones intactas.
    expect(query(request.request).get('activityRowVersion')).toBe(activityVersion);
    expect(query(request.request).get('occurrenceRowVersion')).toBe(occurrenceVersion);
    // DELETE no lleva cuerpo y la categoría no viaja: ya eligió el segmento de la ruta.
    expect(request.request.body).toBeNull();
    request.flush(envelope({ outcome: 'Deleted', occurrenceId: '7' }));
    await settle(fixture);

    // La fila se retira con una única relectura de la fecha afectada, no mutando la lista.
    const refreshes = takeRefresh();
    expect(refreshes.map(entry => entry.request.params.get('date'))).toEqual([day]);
    refreshes[0].flush(envelope([]));
    await settle(fixture);

    expect(view.querySelector('app-table')).toBeNull();
    expect(view.textContent).not.toContain('Seminario');
    expect(view.textContent).toContain('No hay actividades para este día.');
    expect(view.querySelector('[data-deletion-dialog]')).toBeNull();
    // Ninguna relectura del detalle de una ocurrencia que ya no se lee y ningún otro método.
    controller.expectNone(request => request.method === 'GET' && request.url === detailUrl);
    controller.expectNone(request => request.method === 'POST' || request.method === 'PUT');
    expectNoLegacy(controller);
  });

  it('escapa el `+` y el `/` del base64 en la consulta de la baja', async () => {
    const version = '/+//79+Pn68=';
    const { fixture, view } = await dayWith();

    await openPrompt(fixture, view, {
      ...dedicatedDetail, activityRowVersion: version, occurrenceRowVersion: version,
    });
    confirm(fixture, view);

    const request = controller.expectOne(isDeletion);
    expect(request.request.urlWithParams).toBe(`${deletionUrl('teaching')}`
      + '?activityRowVersion=%2F%2B%2F%2F79%2BPn68%3D&occurrenceRowVersion=%2F%2B%2F%2F79%2BPn68%3D');
    expect(query(request.request).get('activityRowVersion')).toBe(version);
    request.flush(envelope({ outcome: 'Deleted', occurrenceId: '7' }));
    await settle(fixture);
    takeRefresh()[0].flush(envelope([]));
    await settle(fixture);
  });

  it('da de baja por la ruta no docente cuando la categoría persistida es OTRO', async () => {
    const other = { ...dedicatedRow, category: 'OTRO' };
    const { fixture, view } = await dayWith([other]);

    await openPrompt(fixture, view, { ...dedicatedDetail, activity: other });
    confirm(fixture, view);

    const request = controller.expectOne(isDeletion);
    expect(request.request.urlWithParams.startsWith(deletionUrl('non-teaching'))).toBe(true);
    request.flush(envelope({ outcome: 'Deleted', occurrenceId: '7' }));
    await settle(fixture);
    const refreshes = takeRefresh();
    expect(refreshes.map(entry => entry.request.params.get('date'))).toEqual([day]);
    refreshes[0].flush(envelope([]));
    await settle(fixture);
    expectNoLegacy(controller);
  });

  it('una confirmación cerrada no reutiliza las versiones de la selección anterior', async () => {
    const { fixture, view } = await dayWith();

    await openPrompt(fixture, view);
    (view.querySelector('[data-action="cancel-deletion"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    await settle(fixture);

    // Confirmar sin diálogo abierto no envía nada: no hay selección vigente que reenviar.
    const home = fixture.componentInstance as unknown as { submitDeletion(): Promise<void> };
    await home.submitDeletion();
    await settle(fixture);
    controller.expectNone(isDeletion);

    // Una nueva confirmación parte de una lectura nueva del detalle, no de las versiones viejas.
    const refreshed = { activityRowVersion: 'bnVldmFzVg==', occurrenceRowVersion: 'bnVldmFzTw==' };
    await openPrompt(fixture, view, { ...dedicatedDetail, ...refreshed });
    confirm(fixture, view);
    const request = controller.expectOne(isDeletion);
    expect(query(request.request).get('activityRowVersion')).toBe(refreshed.activityRowVersion);
    expect(query(request.request).get('occurrenceRowVersion')).toBe(refreshed.occurrenceRowVersion);
    request.flush(envelope({ outcome: 'Deleted', occurrenceId: '7' }));
    await settle(fixture);
    takeRefresh()[0].flush(envelope([]));
    await settle(fixture);
  });

  it('pide recargar cuando la baja responde 409 y no reintenta solo', async () => {
    const { fixture, view } = await dayWith();

    await openPrompt(fixture, view);
    confirm(fixture, view);
    controller.expectOne(isDeletion).flush(
      { title: 'La actividad cambió desde su lectura; vuelva a cargarla antes de darla de baja.' },
      { status: 409, statusText: 'Conflict' },
    );
    await settle(fixture);

    expect(view.querySelector('[role="alert"]')?.textContent).toContain('Volvé a cargarla');
    expect(view.textContent).not.toContain('vuelva a cargarla');
    expect(view.querySelector('[data-deletion-dialog]')).toBeNull();
    // Ningún reintento automático y ninguna lista refrescada con versiones rechazadas.
    controller.expectNone(isDeletion);
    controller.expectNone(request => request.method === 'GET' && request.url === listUrl);

    // Un nuevo intento vuelve a leer el detalle y envía sus versiones, no las rechazadas.
    await openPrompt(fixture, view, {
      ...dedicatedDetail, activityRowVersion: 'ZGVzcHVlcw==', occurrenceRowVersion: 'ZGVzcHVlcw==',
    });
    confirm(fixture, view);
    const retry = controller.expectOne(isDeletion);
    expect(query(retry.request).get('activityRowVersion')).toBe('ZGVzcHVlcw==');
    expect(query(retry.request).get('occurrenceRowVersion')).toBe('ZGVzcHVlcw==');
    retry.flush(envelope({ outcome: 'Deleted', occurrenceId: '7' }));
    await settle(fixture);
    takeRefresh()[0].flush(envelope([]));
    await settle(fixture);
  });

  it('muestra mensajes sanitizados para 403, 404, 400 y 503', async () => {
    const cases = [
      { status: 403, statusText: 'Forbidden', server: 'La categoría persistida de la actividad no corresponde',
        expected: 'No tienes permiso para eliminar actividades de esta categoría.' },
      { status: 404, statusText: 'Not Found', server: 'Ocurrencia inexistente',
        expected: 'La actividad ya no existe o fue eliminada.' },
      { status: 400, statusText: 'Bad Request', server: 'La versión de la actividad enviada no es válida.',
        expected: 'La solicitud de baja no es válida' },
      { status: 503, statusText: 'Service Unavailable', server: 'sql interno del servidor',
        expected: 'No fue posible eliminar la actividad' },
    ];
    const { fixture, view } = await dayWith();

    for (const current of cases) {
      await openPrompt(fixture, view);
      confirm(fixture, view);
      controller.expectOne(isDeletion).flush({ title: current.server },
        { status: current.status, statusText: current.statusText });
      await settle(fixture);

      expect(view.querySelector('[role="alert"]')?.textContent).toContain(current.expected);
      expect(view.textContent).not.toContain(current.server);
      expect(view.querySelector('[data-deletion-dialog]')).toBeNull();
      // Ningún fallo refresca la lista ni deja una versión obsoleta utilizable.
      controller.expectNone(request => request.method === 'GET' && request.url === listUrl);
    }
  });

  it('no agrega la baja al calendario semanal', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    fixture.componentInstance.form.patchValue({ date: day });
    submit(fixture, 'filters');
    const week = controller.match(request => request.url === listUrl);
    expect(week).toHaveLength(7);
    for (const [index, request] of week.entries()) {
      request.flush(envelope(index === 3 ? [dedicatedRow] : []));
    }
    await settle(fixture);

    // La semana conserva sus enlaces y no ofrece acciones de fila.
    expect(view.querySelector('time[datetime="2024-05-02"]')?.closest('article')?.textContent)
      .toContain('Seminario');
    expect(view.querySelector('[aria-label="Eliminar Seminario"]')).toBeNull();
  });

  it('no agrega nada al modo legado de solo lectura', async () => {
    const fixture = await legacy(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities', [legacyRow]);

    expect(view.querySelector('[aria-label="Eliminar Seminario"]')).toBeNull();

    const table = fixture.debugElement.query(By.directive(Table)).componentInstance as Table;
    table.actionEvent.emit({ id: 7, actionKey: 'deletion' });
    await settle(fixture);

    expect(view.querySelector('[data-deletion-dialog]')).toBeNull();
    controller.expectNone(isDeletion);
    controller.expectNone(request => request.url === detailUrl);
    expectNoLegacy(controller);
  });
});
