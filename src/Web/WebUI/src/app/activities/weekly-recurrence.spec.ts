import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ActivitiesHome } from './activities-home';
import {
  day, dedicated, dedicatedDetail, dedicatedRow, envelope, expectNoLegacy, loadDay, settle, submit,
} from './activities-test-helpers';

/** Fechas civiles usadas por las pruebas de la serie semanal. */
const limitDay = '2024-05-16';
/** Límite que genera exactamente 52 ocurrencias desde el 2024-01-01 inclusive. */
const lastOf52 = '2024-12-23';
/** Una semana más que el tope: 53 ocurrencias. */
const lastOf53 = '2024-12-30';

const listUrl = '/api/activities/dedicated';
const createUrl = `${listUrl}/teaching`;
/** Claves del alta individual: sin límite el cuerpo es exactamente el anterior. */
const singleCreateKeys = [
  'courseCode', 'date', 'description', 'end', 'period', 'published', 'sectionCode', 'start', 'title', 'type',
];

describe('ActivitiesHome y la recurrencia semanal del alta', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  /** Abre el alta con la agenda diaria ya cargada y completa los campos indicados. */
  async function openCreate(fixture: ComponentFixture<ActivitiesHome>,
    values: Record<string, unknown>): Promise<HTMLElement> {
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, listUrl, [dedicatedRow]);
    (view.querySelector('[data-action="create"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    fixture.componentInstance.activityForm.patchValue({ category: 'DOCENCIA', type: 'CLASE',
      title: 'Serie de prueba', description: 'Detalle', published: true, date: day, start: '11:00', end: '12:30',
      period: '2024', course: 'ICI', section: '1', ...values });
    fixture.detectChanges();
    return view;
  }

  /** Peticiones de refresco del calendario emitidas por el guardado. */
  function refreshes() {
    return controller.match(item => item.url === listUrl);
  }

  it('sin límite no envía el campo y conserva el alta individual con un solo refresco', async () => {
    const fixture = await dedicated(controller);
    const view = await openCreate(fixture, { repeatUntil: '' });

    // El campo es opcional y está en el alta, con su regla a la vista.
    expect((view.querySelector('#activity-form-repeat-until') as HTMLInputElement).value).toBe('');
    expect(view.textContent).toContain('cada 7 días');
    expect(view.textContent).toContain('52');
    expect(view.textContent).toContain('una ocurrencia');

    submit(fixture, 'activity');
    const request = controller.expectOne(item => item.method === 'POST' && item.url === createUrl);
    const body = request.request.body as Record<string, unknown>;
    expect(Object.keys(body).sort()).toEqual(singleCreateKeys);
    expect(JSON.stringify(body)).not.toContain('repeatUntil');
    request.flush(envelope({ outcome: 'Created', activity: { activity: { ...dedicatedRow, id: '99' },
      description: null, period: '2024' } }), { status: 201, statusText: 'Created' });
    await settle(fixture);

    // La fecha de origen se refresca una sola vez, como antes de la recurrencia.
    const list = refreshes();
    expect(list).toHaveLength(1);
    expect(list[0].request.params.get('date')).toBe(day);
    list[0].flush(envelope([dedicatedRow]));
    await settle(fixture);
    controller.expectOne(`${listUrl}/occurrences/99`).flush(envelope({
      ...dedicatedDetail, activity: { ...dedicatedRow, id: '99' } }));
    await settle(fixture);

    expect(view.querySelector('form[data-form="activity"]')).toBeNull();
    expectNoLegacy(controller);
  });

  it('envía el límite como AAAA-MM-DD y refresca cada fecha afectada una sola vez', async () => {
    const fixture = await dedicated(controller);
    const view = await openCreate(fixture, { repeatUntil: limitDay });

    submit(fixture, 'activity');
    const request = controller.expectOne(item => item.method === 'POST' && item.url === createUrl);
    expect((request.request.body as Record<string, unknown>)['repeatUntil']).toBe(limitDay);
    request.flush(envelope({ outcome: 'Created', occurrenceIds: ['99', '100', '101'],
      activity: { activity: { ...dedicatedRow, id: '99' }, description: null, period: '2024' } }),
    { status: 201, statusText: 'Created' });
    await settle(fixture);

    // Solo las fechas conocidas del formulario y la vista visible, agrupadas por fecha: no hay
    // una petición por ocurrencia ni por la fecha intermedia de la serie.
    const list = refreshes();
    expect(list.map(item => item.request.params.get('date')).sort()).toEqual([day, limitDay]);
    for (const item of list) item.flush(envelope([dedicatedRow]));
    await settle(fixture);
    // `occurrenceIds` confirma la serie: el detalle releído es el primero de la serie.
    controller.expectOne(`${listUrl}/occurrences/99`).flush(envelope({
      ...dedicatedDetail, activity: { ...dedicatedRow, id: '99' } }));
    await settle(fixture);

    expect(view.querySelector('form[data-form="activity"]')).toBeNull();
    expectNoLegacy(controller);
  });

  it('rechaza un límite anterior a la fecha sin enviar el alta ni descartar lo ingresado', async () => {
    const fixture = await dedicated(controller);
    const view = await openCreate(fixture, { repeatUntil: '2024-05-01', title: 'Serie inválida' });

    submit(fixture, 'activity');
    controller.expectNone(item => item.method === 'POST');
    controller.expectNone(item => item.url === listUrl);

    expect(view.querySelector('[data-repeat-error]')?.textContent)
      .toContain('no puede ser anterior a la fecha');
    expect((view.querySelector('#activity-form-repeat-until') as HTMLInputElement).value).toBe('2024-05-01');
    expect((view.querySelector('#activity-form-title') as HTMLInputElement).value).toBe('Serie inválida');
    expect(view.querySelector('[data-form-error]')).toBeNull();
  });

  it('rechaza una serie de 53 ocurrencias sin enviar el alta', async () => {
    const fixture = await dedicated(controller);
    const view = await openCreate(fixture, { date: '2024-01-01', repeatUntil: lastOf53 });

    submit(fixture, 'activity');
    controller.expectNone(item => item.method === 'POST');
    controller.expectNone(item => item.url === listUrl);

    expect(view.querySelector('[data-repeat-error]')?.textContent).toContain('52 ocurrencias');
    expect((view.querySelector('#activity-form-repeat-until') as HTMLInputElement).value).toBe(lastOf53);
    expect(view.querySelector('form[data-form="activity"]')).not.toBeNull();
  });

  it('acepta el límite que genera exactamente 52 ocurrencias', async () => {
    const fixture = await dedicated(controller);
    const view = await openCreate(fixture, { date: '2024-01-01', repeatUntil: lastOf52 });

    submit(fixture, 'activity');
    controller.expectNone(item => item.url === listUrl);
    expect(view.querySelector('[data-repeat-error]')).toBeNull();
    const request = controller.expectOne(item => item.method === 'POST' && item.url === createUrl);
    expect((request.request.body as Record<string, unknown>)['repeatUntil']).toBe(lastOf52);
    request.flush(envelope({ outcome: 'Created', occurrenceIds: ['99'],
      activity: { activity: { ...dedicatedRow, id: '99' }, description: null, period: '2024' } }),
    { status: 201, statusText: 'Created' });
    await settle(fixture);

    for (const item of refreshes()) item.flush(envelope([]));
    await settle(fixture);
    controller.expectOne(`${listUrl}/occurrences/99`).flush(envelope({
      ...dedicatedDetail, activity: { ...dedicatedRow, id: '99' } }));
    await settle(fixture);
    expect(view.querySelector('form[data-form="activity"]')).toBeNull();
  });

  it('la edición no muestra el límite y nunca lo envía en el PUT', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, listUrl, [dedicatedRow]);

    (view.querySelector('[aria-label="Editar Seminario"]') as HTMLButtonElement).click();
    controller.expectOne(`${listUrl}/occurrences/7`).flush(envelope(dedicatedDetail));
    await settle(fixture);

    expect(view.querySelector('#activity-form-repeat-until')).toBeNull();
    expect(view.textContent).not.toContain('Repetir hasta');

    submit(fixture, 'activity');
    const request = controller.expectOne(item => item.method === 'PUT'
      && item.url === `${listUrl}/teaching/occurrences/7`);
    const body = request.request.body as Record<string, unknown>;
    expect(Object.keys(body)).not.toContain('repeatUntil');
    expect(JSON.stringify(body)).not.toContain('repeatUntil');
    request.flush(envelope(dedicatedDetail));
    await settle(fixture);

    for (const item of refreshes()) item.flush(envelope([dedicatedRow]));
    await settle(fixture);
    controller.expectOne(`${listUrl}/occurrences/7`).flush(envelope(dedicatedDetail));
    await settle(fixture);
    expectNoLegacy(controller);
  });

  it('conserva los valores y el límite cuando el servidor rechaza el alta con 400', async () => {
    const fixture = await dedicated(controller);
    const view = await openCreate(fixture, { repeatUntil: limitDay, title: 'Serie rechazada' });

    submit(fixture, 'activity');
    controller.expectOne(item => item.method === 'POST' && item.url === createUrl).flush(
      { title: 'La fecha límite de la serie no es válida.' },
      { status: 400, statusText: 'Bad Request' });
    await settle(fixture);

    expect(view.querySelector('form[data-form="activity"]')).not.toBeNull();
    expect((view.querySelector('#activity-form-repeat-until') as HTMLInputElement).value).toBe(limitDay);
    expect((view.querySelector('#activity-form-title') as HTMLInputElement).value).toBe('Serie rechazada');
    expect(view.querySelector('[data-form-error]')?.textContent).toContain('Revisá los datos');
    expect(view.querySelector('[data-form-error]')?.textContent).not.toContain('fecha límite');
    controller.expectNone(item => item.url === listUrl);
  });
});
