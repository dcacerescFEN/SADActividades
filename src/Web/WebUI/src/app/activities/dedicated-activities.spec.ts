import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ActivitiesHome } from './activities-home';

const legacyCatalogs = { success: true, message: '', data: {
  categories: [{ value: '-100', text: 'Todas' }], types: [{ value: 'SEMINARIO', text: 'SEMINARIO' }],
  sectors: [{ value: 'TODOS', text: 'Todos' }], locations: [{ value: 'TODAS', text: 'Todas' }],
} };
const dedicatedCatalogs = { success: true, message: '', data: {
  categories: [{ value: '1', text: 'Docentes' }, { value: '0', text: 'No docentes' }, { value: '-100', text: 'Todas' }],
  types: [{ value: 'SEMINARIO', text: 'SEMINARIO' }, { value: 'CLASE', text: 'CLASE' }],
  sectors: [{ value: 'TODOS', text: 'Todos' }, { value: 'TORRE', text: 'TORRE' }],
  locations: [{ value: 'TODAS', text: 'Todas' }, { value: 'A1', text: 'A1' }],
} };
const legacyRow = { id: 7, title: 'Seminario', course: null, professor: 'Ana', category: 'DOCENCIA', type: 'SEMINARIO',
  date: '02/05/2024', start: '09:00', end: '10:00', rooms: 'Sala 1', published: true, suspended: false };
const legacyDetail = { id: 7, title: 'Seminario', description: 'Descripción legada', courseCode: '', section: '',
  module: '', period: '', type: 'SEMINARIO', date: '02/05/2024', start: '09:00', end: '10:00', rooms: 'Sala 1',
  published: true };
const dedicatedRow = { id: '7', legacyFolio: 120, title: 'Seminario', type: 'SEMINARIO', category: 'DOCENCIA',
  course: 'ICI', section: '1', date: '02/05/2024', start: '09:00', end: '10:00', rooms: 'Sala 1', published: true,
  suspended: false };
const activityVersion = 'YWN0aXZpdHkx';
const occurrenceVersion = 'b2NjdXJyZW5jZTE=';
const dedicatedDetail = { activity: dedicatedRow, description: 'Descripción dedicada', period: '2024',
  activityRowVersion: activityVersion, occurrenceRowVersion: occurrenceVersion };
const day = '2024-05-02';
const envelope = (data: unknown) => ({ success: true, message: '', data });

/** Rutas legadas: nunca deben usarse cuando la pantalla eligió el origen dedicado. */
function isLegacy(url: string): boolean {
  return url === '/api/activities' || (url.startsWith('/api/activities/') && !url.startsWith('/api/activities/dedicated'));
}

describe('ActivitiesHome en modo dedicado', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  /** Crea la pantalla sin resolver la sonda de origen. */
  function open(): ComponentFixture<ActivitiesHome> {
    const fixture = TestBed.createComponent(ActivitiesHome);
    fixture.detectChanges();
    return fixture;
  }

  /**
   * Deja correr las promesas encadenadas de la pantalla: cada lectura resuelve un observable
   * y la continuación de la cadena corre en microtareas posteriores.
   */
  async function settle(fixture: ComponentFixture<ActivitiesHome>): Promise<void> {
    await new Promise<void>(resolve => { setTimeout(() => resolve(), 0); });
    fixture.detectChanges();
  }

  /** Responde la sonda de origen con el estado indicado. */
  function probe(fixture: ComponentFixture<ActivitiesHome>, status = 200): void {
    controller.expectOne(request => request.url === '/api/activities/dedicated/catalogs').flush(
      status === 200 ? dedicatedCatalogs : {},
      { status, statusText: status === 200 ? 'OK' : 'Not Found' },
    );
    fixture.detectChanges();
  }

  /** Crea la pantalla y deja resuelta la sonda dedicada. */
  async function dedicated(): Promise<ComponentFixture<ActivitiesHome>> {
    const fixture = open();
    probe(fixture);
    await settle(fixture);
    return fixture;
  }

  /** Crea la pantalla y resuelve la sonda con 404 más los catálogos legados. */
  async function legacy(): Promise<ComponentFixture<ActivitiesHome>> {
    const fixture = open();
    probe(fixture, 404);
    await settle(fixture);
    controller.expectOne(request => request.url === '/api/activities/catalogs').flush(legacyCatalogs);
    await settle(fixture);
    return fixture;
  }

  /** Envía un formulario por su evento público de Angular. */
  function submit(fixture: ComponentFixture<ActivitiesHome>, form: 'filters' | 'activity'): void {
    fixture.debugElement.query(By.css(`form[data-form="${form}"]`)).triggerEventHandler('ngSubmit');
    fixture.detectChanges();
  }

  /** Consulta la agenda del día indicada y responde con las filas recibidas. */
  async function loadDay(fixture: ComponentFixture<ActivitiesHome>, url: string, rows: object[]): Promise<void> {
    fixture.componentInstance.form.patchValue({ date: day });
    (fixture.nativeElement.querySelector('[data-view="day"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    submit(fixture, 'filters');
    controller.expectOne(request => request.url === url && request.params.get('date') === day)
      .flush(envelope(rows));
    await settle(fixture);
  }

  /** Comprueba que no haya quedado abierta ninguna petición legada. */
  function expectNoLegacy(): void {
    controller.expectNone(request => isLegacy(request.url));
  }

  it('detecta el modo dedicado y consulta el calendario, el contador y el detalle dedicados', async () => {
    const fixture = await dedicated();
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
    expectNoLegacy();
  });

  it('descarta un detalle en curso al cerrar el formulario', async () => {
    const fixture = await dedicated();
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(fixture, '/api/activities/dedicated', [dedicatedRow]);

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
    const fixture = await dedicated();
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
    expectNoLegacy();
  });

  it('conserva el camino legado cuando la sonda responde 404', async () => {
    const fixture = await legacy();
    const view = fixture.nativeElement as HTMLElement;
    expect(view.querySelector('[data-action="create"]')).toBeNull();

    await loadDay(fixture, '/api/activities', [legacyRow]);
    expect(view.querySelector('app-table')?.textContent).toContain('Seminario');

    (view.querySelector('[aria-label="Ver detalle de Seminario"]') as HTMLButtonElement).click();
    controller.expectOne('/api/activities/7').flush(envelope(legacyDetail));
    await settle(fixture);
    expect(view.querySelector('[aria-label="Detalle de actividad"]')?.textContent).toContain('Descripción legada');
    controller.expectNone(request => request.url === '/api/activities/dedicated');
  });

  it('crea por la ruta docente sin enviar categoría y refresca solo la fecha de origen', async () => {
    const fixture = await dedicated();
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(fixture, '/api/activities/dedicated', [dedicatedRow]);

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
    expectNoLegacy();
  });

  it('edita con las versiones del detalle y la segunda edición usa las nuevas', async () => {
    const fixture = await dedicated();
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(fixture, '/api/activities/dedicated', [dedicatedRow]);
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
    expectNoLegacy();
  });

  it('pide recargar la actividad cuando la edición responde 409', async () => {
    const fixture = await dedicated();
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(fixture, '/api/activities/dedicated', [dedicatedRow]);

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
    const fixture = await dedicated();
    const view = fixture.nativeElement as HTMLElement;
    await loadDay(fixture, '/api/activities/dedicated', [dedicatedRow]);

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
    const fixture = await dedicated();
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
    expectNoLegacy();
  });
});
