import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ActivitiesHome } from './activities-home';
import { Table } from '../shared/components/table';
import {
  activityVersion, day, dedicated, dedicatedCatalogs, dedicatedDetail, dedicatedRow, envelope, expectNoLegacy,
  legacy, legacyDetail, legacyRow, loadDay, occurrenceVersion, settle, submit,
} from './activities-test-helpers';

describe('ActivitiesHome en modo dedicado', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  it('detecta el modo dedicado y consulta el calendario, el contador y el detalle dedicados', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    expect(view.querySelector('[data-action="create"]')).not.toBeNull();

    fixture.componentInstance.form.patchValue({ date: day });
    (view.querySelector('[data-view="day"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    submit(fixture, 'filters');
    const list = controller.expectOne(request => request.url === '/api/activities/dedicated');
    expect(list.request.params.get('date')).toBe(day);
    expect(list.request.params.get('category')).toBe('-100');
    expect(list.request.params.get('sector')).toBe('TODOS');
    expect(list.request.params.get('location')).toBe('TODAS');
    list.flush(envelope([dedicatedRow]));
    await settle(fixture);

    expect(view.querySelector('app-table')?.textContent).toContain('Seminario');
    expect(view.querySelector('app-table')?.textContent).toContain('ICI');
    expect(view.textContent).toContain('Total: 1');

    (view.querySelector('[aria-label="Ver detalle de Seminario"]') as HTMLButtonElement).click();
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope(dedicatedDetail));
    await settle(fixture);
    expect(view.querySelector('[aria-label="Detalle de actividad"]')?.textContent)
      .toContain('Descripción dedicada');

    // Cambiar el sector recarga los catálogos por la ruta dedicada, no por la legada.
    fixture.componentInstance.form.controls.sector.setValue('TORRE');
    const filters = controller.expectOne(request => request.url === '/api/activities/dedicated/catalogs');
    expect(filters.request.params.get('sector')).toBe('TORRE');
    expect(filters.request.params.get('category')).toBe('TODAS');
    filters.flush(dedicatedCatalogs);
    await settle(fixture);
    expectNoLegacy(controller);
  });

  // FALLABA antes del arreglo: la pantalla mostraba el alta con las lecturas habilitadas
  // aunque la ruta de escritura respondiera 404.
  it('oculta el alta cuando las escrituras están deshabilitadas sin culpar a los permisos', async () => {
    const fixture = await dedicated(controller, 404);
    const view = fixture.nativeElement as HTMLElement;

    expect(view.querySelector('[data-action="create"]')).toBeNull();
    expect(view.textContent).not.toContain('permiso para registrar actividades');
    // Una sola sonda por sesión de pantalla y ninguna lectura lista asociada.
    controller.expectNone(request => request.url === '/api/activities/dedicated');
    expectNoLegacy(controller);
  });

  // FALLABA antes del arreglo: la fila sin clasificación ofrecía una edición que ninguna
  // ruta autoriza.
  it('no ofrece la edición de una fila sin clasificación verificada', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated',
      [{ ...dedicatedRow, id: '8', title: 'Sin clasificar', category: 'SIN_CLASIFICAR' }]);

    expect(view.querySelector('[aria-label="Editar Sin clasificar"]')).toBeNull();
    expect(view.querySelector('[aria-label="Ver detalle de Sin clasificar"]')).not.toBeNull();
  });

  it('explica la falta de clasificación si la edición se alcanza igual', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated',
      [{ ...dedicatedRow, id: '8', title: 'Sin clasificar', category: 'SIN_CLASIFICAR' }]);

    // La acción no se ofrece; si igual se dispara, el mensaje no culpa a los permisos.
    const table = fixture.debugElement.query(By.directive(Table)).componentInstance as Table;
    table.actionEvent.emit({ id: '8', actionKey: 'edit' });
    controller.expectOne('/api/activities/dedicated/occurrences/8').flush(envelope({
      ...dedicatedDetail,
      activity: { ...dedicatedRow, id: '8', title: 'Sin clasificar', category: 'SIN_CLASIFICAR' },
    }));
    await settle(fixture);

    expect(view.querySelector('[role="alert"]')?.textContent).toContain('no tiene una clasificación verificada');
    expect(view.querySelector('[role="alert"]')?.textContent).not.toContain('permiso');
    expect(view.querySelector('form[data-form="activity"]')).toBeNull();
  });

  it('descarta un detalle en curso al cerrar el formulario', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', [dedicatedRow]);

    (view.querySelector('[aria-label="Ver detalle de Seminario"]') as HTMLButtonElement).click();
    const pending = controller.expectOne('/api/activities/dedicated/occurrences/7');
    (view.querySelector('[data-action="create"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    (view.querySelector('[data-action="cancel"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    pending.flush(envelope(dedicatedDetail));
    await settle(fixture);

    expect(view.querySelector('form[data-form="activity"]')).toBeNull();
    expect(view.querySelector('[aria-label="Detalle de actividad"]')).toBeNull();
  });

  it('renderiza la semana dedicada y su contador', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    fixture.componentInstance.form.patchValue({ date: day });
    submit(fixture, 'filters');
    const week = controller.match(request => request.url === '/api/activities/dedicated');
    expect(week).toHaveLength(7);
    expect(week[3].request.params.get('date')).toBe(day);
    for (const [index, request] of week.entries()) request.flush(envelope(index === 3 ? [dedicatedRow] : []));
    await settle(fixture);

    expect(view.querySelectorAll('time[datetime]')).toHaveLength(7);
    expect(view.querySelector('time[datetime="2024-05-02"]')?.closest('article')?.textContent)
      .toContain('Seminario');
    expect(view.textContent).toContain('Total: 1');
    expectNoLegacy(controller);
  });

  it('conserva el camino legado cuando la sonda responde 404', async () => {
    const fixture = await legacy(controller);
    const view = fixture.nativeElement as HTMLElement;
    expect(view.querySelector('[data-action="create"]')).toBeNull();

    await loadDay(controller, fixture, '/api/activities', [legacyRow]);
    expect(view.querySelector('app-table')?.textContent).toContain('Seminario');

    (view.querySelector('[aria-label="Ver detalle de Seminario"]') as HTMLButtonElement).click();
    controller.expectOne('/api/activities/7').flush(envelope(legacyDetail));
    await settle(fixture);
    expect(view.querySelector('[aria-label="Detalle de actividad"]')?.textContent).toContain('Descripción legada');
    controller.expectNone(request => request.url === '/api/activities/dedicated');
  });

  it('crea por la ruta docente sin enviar categoría y refresca solo la fecha de origen', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', [dedicatedRow]);

    (view.querySelector('[data-action="create"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(view.querySelector('form[data-form="activity"]')).not.toBeNull();
    fixture.componentInstance.activityForm.patchValue({ category: 'DOCENCIA', type: 'CLASE',
      title: 'Nueva actividad', description: 'Detalle nuevo', published: true, date: day, start: '11:00',
      end: '12:30', period: '2024', course: 'ICI', section: '1' });
    fixture.detectChanges();
    submit(fixture, 'activity');

    const request = controller.expectOne(item => item.method === 'POST'
      && item.url === '/api/activities/dedicated/teaching');
    const body = request.request.body as Record<string, unknown>;
    expect(Object.keys(body)).not.toContain('category');
    expect(JSON.stringify(body)).not.toContain('DOCENCIA');
    expect(body).toMatchObject({ type: 'CLASE', title: 'Nueva actividad', description: 'Detalle nuevo',
      date: day, start: '11:00', end: '12:30', published: true, period: '2024', courseCode: 'ICI',
      sectionCode: '1' });
    request.flush(envelope({ outcome: 'Created', activity: { activity: { ...dedicatedRow, id: '99',
      title: 'Nueva actividad' }, description: 'Detalle nuevo', period: '2024' } }),
    { status: 201, statusText: 'Created' });
    await settle(fixture);

    // Se refresca solo la fecha de origen: una consulta, no la semana completa.
    const refresh = controller.expectOne(item => item.url === '/api/activities/dedicated');
    expect(refresh.request.params.get('date')).toBe(day);
    refresh.flush(envelope([dedicatedRow, { ...dedicatedRow, id: '99', title: 'Nueva actividad' }]));
    await settle(fixture);

    controller.expectOne('/api/activities/dedicated/occurrences/99')
      .flush(envelope({ ...dedicatedDetail, activity: { ...dedicatedRow, id: '99', title: 'Nueva actividad' } }));
    await settle(fixture);

    expect(view.querySelector('form[data-form="activity"]')).toBeNull();
    expect(view.querySelector('app-table')?.textContent).toContain('Nueva actividad');
    expectNoLegacy(controller);
  });

  it('edita con las versiones del detalle y la segunda edición usa las nuevas', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', [dedicatedRow]);
    const form = fixture.componentInstance.activityForm;

    (view.querySelector('[aria-label="Editar Seminario"]') as HTMLButtonElement).click();
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope(dedicatedDetail));
    await settle(fixture);
    expect(form.controls.title.value).toBe('Seminario');
    expect(form.controls.period.value).toBe('2024');
    expect((view.querySelector('#activity-form-date') as HTMLInputElement).value).toBe(day);

    submit(fixture, 'activity');
    const first = controller.expectOne(item => item.method === 'PUT'
      && item.url === '/api/activities/dedicated/teaching/occurrences/7');
    expect(first.request.body).toMatchObject({ activityRowVersion: activityVersion,
      occurrenceRowVersion: occurrenceVersion });
    expect(Object.keys(first.request.body as Record<string, unknown>)).not.toContain('type');
    expect(Object.keys(first.request.body as Record<string, unknown>)).not.toContain('category');
    first.flush(envelope({ ...dedicatedDetail, activityRowVersion: 'nuevaActividad',
      occurrenceRowVersion: 'nuevaOcurrencia' }));
    await settle(fixture);

    // La pantalla relee la fecha de origen y el detalle desde el mismo modo.
    controller.expectOne(item => item.url === '/api/activities/dedicated')
      .flush(envelope([{ ...dedicatedRow, title: 'Seminario editado' }]));
    await settle(fixture);
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope({ ...dedicatedDetail,
      activity: { ...dedicatedRow, title: 'Seminario editado' }, activityRowVersion: 'nuevaActividad',
      occurrenceRowVersion: 'nuevaOcurrencia' }));
    await settle(fixture);
    expect(view.querySelector('app-table')?.textContent).toContain('Seminario editado');

    (view.querySelector('[aria-label="Editar Seminario editado"]') as HTMLButtonElement).click();
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope({ ...dedicatedDetail,
      activity: { ...dedicatedRow, title: 'Seminario editado' }, activityRowVersion: 'nuevaActividad',
      occurrenceRowVersion: 'nuevaOcurrencia' }));
    await settle(fixture);
    submit(fixture, 'activity');
    const second = controller.expectOne(item => item.method === 'PUT'
      && item.url === '/api/activities/dedicated/teaching/occurrences/7');
    expect(second.request.body).toMatchObject({ activityRowVersion: 'nuevaActividad',
      occurrenceRowVersion: 'nuevaOcurrencia' });
    second.flush(envelope({ ...dedicatedDetail, activityRowVersion: 'terceraActividad',
      occurrenceRowVersion: 'terceraOcurrencia' }));
    await settle(fixture);

    controller.expectOne(item => item.url === '/api/activities/dedicated').flush(envelope([]));
    await settle(fixture);
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope(dedicatedDetail));
    await settle(fixture);
    expectNoLegacy(controller);
  });

  it('pide recargar la actividad cuando la edición responde 409', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', [dedicatedRow]);

    (view.querySelector('[aria-label="Editar Seminario"]') as HTMLButtonElement).click();
    controller.expectOne('/api/activities/dedicated/occurrences/7').flush(envelope(dedicatedDetail));
    await settle(fixture);
    fixture.componentInstance.activityForm.patchValue({ title: 'Título cambiado' });
    fixture.detectChanges();
    submit(fixture, 'activity');
    controller.expectOne(item => item.method === 'PUT').flush(
      { title: 'La actividad cambió desde su lectura; vuelva a cargarla antes de editarla.' },
      { status: 409, statusText: 'Conflict' },
    );
    await settle(fixture);

    expect(view.querySelector('form[data-form="activity"]')).not.toBeNull();
    expect((view.querySelector('#activity-form-title') as HTMLInputElement).value).toBe('Título cambiado');
    expect(view.querySelector('[data-form-error]')?.textContent).toContain('Volvé a cargarla');
  });

  it('conserva los valores y muestra un mensaje sanitizado cuando el alta responde 400', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(controller, fixture, '/api/activities/dedicated', [dedicatedRow]);

    (view.querySelector('[data-action="create"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    fixture.componentInstance.activityForm.patchValue({ category: 'OTRO', type: 'CLASE',
      title: 'Actividad con datos inválidos' });
    fixture.detectChanges();
    submit(fixture, 'activity');
    controller.expectOne(item => item.method === 'POST'
      && item.url === '/api/activities/dedicated/non-teaching').flush(
      { title: 'La fecha u horario de la actividad no son válidos.' },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle(fixture);

    const alert = view.querySelector('[data-form-error]');
    expect(view.querySelector('form[data-form="activity"]')).not.toBeNull();
    expect((view.querySelector('#activity-form-title') as HTMLInputElement).value)
      .toBe('Actividad con datos inválidos');
    expect(alert?.textContent).toContain('Revisá los datos');
    expect(alert?.textContent).not.toContain('La fecha u horario');
  });

  it('no cae al legado cuando la consulta dedicada falla', async () => {
    const fixture = await dedicated(controller);
    const view = fixture.nativeElement as HTMLElement;
    fixture.componentInstance.form.patchValue({ date: day });
    (view.querySelector('[data-view="day"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    submit(fixture, 'filters');
    controller.expectOne(item => item.url === '/api/activities/dedicated').flush(
      { title: 'La consulta del catálogo de pruebas no está disponible.' },
      { status: 503, statusText: 'Service Unavailable' },
    );
    await settle(fixture);

    expect(view.querySelector('[role="alert"]')?.textContent).toContain('No fue posible cargar las actividades.');
    expect(view.textContent).not.toContain('catálogo de pruebas');
    expectNoLegacy(controller);
  });
});
