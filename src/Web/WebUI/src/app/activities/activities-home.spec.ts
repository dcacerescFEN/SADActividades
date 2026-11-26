import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ActivitiesHome } from './activities-home';

const catalogs = { success: true, message: '', data: {
  categories: [{ value: '-100', text: 'Todas' }], types: [{ value: 'SEMINARIO', text: 'SEMINARIO' }],
  sectors: [{ value: 'TODOS', text: 'Todos' }], locations: [{ value: 'TODAS', text: 'Todas' }],
} };
const row = { id: 7, title: 'Seminario', course: null, professor: 'Ana', category: 'DOCENCIA', type: 'SEMINARIO',
  date: '01/05/2024', start: '09:00', end: '10:00', studentType: null, modality: null, promotion: null,
  rooms: 'Sala 1', published: true, suspended: false };
const emptyPage = { success: true, message: '', data: [] };

describe('ActivitiesHome', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  /**
   * Crea la pantalla y resuelve la sonda de origen con 404, de modo que la pantalla use
   * el camino legado, y luego la carga inicial de catálogos legados.
   */
  async function create(mode: 'day' | 'week' = 'day'): Promise<ComponentFixture<ActivitiesHome>> {
    const fixture = TestBed.createComponent(ActivitiesHome);
    fixture.detectChanges();
    controller.expectOne(request => request.url === '/api/activities/dedicated/catalogs')
      .flush({}, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    controller.expectOne(request => request.url === '/api/activities/catalogs').flush(catalogs);
    if (mode === 'day') fixture.nativeElement.querySelector('[data-view="day"]')?.click();
    fixture.detectChanges();
    return fixture;
  }

  /** Envía el formulario de filtros por su evento público de Angular. */
  function submit(fixture: ComponentFixture<ActivitiesHome>): void {
    fixture.debugElement.query(By.css('form[data-form="filters"]')).triggerEventHandler('ngSubmit');
    fixture.detectChanges();
  }

  /** Responde la consulta del calendario con el cuerpo indicado. */
  function answer(fixture: ComponentFixture<ActivitiesHome>, body: object, status = 200) {
    controller.expectOne(request => request.url === '/api/activities')
      .flush(body, { status, statusText: status === 200 ? 'OK' : 'Error' });
    fixture.detectChanges();
  }

  it('muestra la semana por defecto y abre la agenda del día con los mismos filtros', async () => {
    const fixture = await create('week');
    const view = fixture.nativeElement as HTMLElement;
    expect(view.querySelector('[data-view="week"]')?.getAttribute('aria-pressed')).toBe('true');
    fixture.componentInstance.form.patchValue({ date: '2024-06-02', category: '1' });
    submit(fixture);
    const week = controller.match(item => item.url === '/api/activities');
    expect(week.map(item => item.request.params.get('date'))).toEqual([
      '2024-05-27', '2024-05-28', '2024-05-29', '2024-05-30', '2024-05-31', '2024-06-01', '2024-06-02',
    ]);
    for (const item of [...week].reverse()) {
      expect(item.request.params.get('category')).toBe('1');
      item.flush(item === week[6] ? { ...emptyPage, data: [{ ...row, date: '02/06/2024' }] } : emptyPage);
    }
    await fixture.whenStable();
    fixture.detectChanges();
    expect(view.querySelectorAll('time[datetime]')).toHaveLength(7);
    expect(view.querySelector('time[datetime="2024-06-02"]')?.closest('article')?.textContent).toContain('Seminario');
    view.querySelector<HTMLButtonElement>('[data-view="day"]')?.click();
    const day = controller.expectOne(item => item.url === '/api/activities');
    expect(day.request.params.get('date')).toBe('2024-06-02');
    expect(day.request.params.get('category')).toBe('1');
    day.flush({ ...emptyPage, data: [row] });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(view.querySelector('[data-view="day"]')?.getAttribute('aria-pressed')).toBe('true');
    expect(view.querySelector('app-table')?.textContent).toContain('Seminario');
  });

  it('no presenta una semana parcial como válida si falla una de sus consultas', async () => {
    const fixture = await create('week');
    submit(fixture);
    const requests = controller.match(item => item.url === '/api/activities');
    expect(requests).toHaveLength(7);
    requests[0].flush({ ...emptyPage, data: [row] });
    requests[1].flush({ detail: 'sql interno' }, { status: 503, statusText: 'Error' });
    expect(requests.slice(2).every(request => request.cancelled)).toBe(true);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain('No fue posible cargar');
    expect(fixture.nativeElement.textContent).not.toContain('Seminario');
  });

  it('muestra la carga, las filas y el detalle de una actividad', async () => {
    const fixture = await create();
    submit(fixture);
    expect(fixture.nativeElement.querySelector('p[role="status"]')?.textContent).toContain('Cargando actividades');

    answer(fixture, { success: true, message: '', data: [row] });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-table')?.textContent).toContain('Seminario');
    expect(fixture.nativeElement.querySelector('app-table')?.textContent).toContain('Ana');
    expect(fixture.nativeElement.textContent).toContain('Total: 1');

    (fixture.debugElement.query(By.css('[aria-label="Ver detalle de Seminario"]')).nativeElement as HTMLButtonElement).click();
    controller.expectOne('/api/activities/7').flush({ success: true, message: '', data: {
      id: 7, title: 'Seminario', description: 'Descripción del detalle', courseCode: '', section: '',
      module: '', period: '', type: 'SEMINARIO', date: '01/05/2024', start: '09:00', end: '10:00',
      rooms: 'Sala 1', published: true,
    } });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[aria-label="Detalle de actividad"]')?.textContent)
      .toContain('Descripción del detalle');
  });

  it('informa cuando el día no tiene actividades', async () => {
    const fixture = await create();
    submit(fixture);
    answer(fixture, emptyPage);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No hay actividades para este día.');
  });

  it('muestra un error sanitizado sin exponer detalles internos', async () => {
    const fixture = await create();
    submit(fixture);
    answer(fixture, { detail: 'sql secreto' }, 503);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent)
      .toContain('No fue posible cargar las actividades.');
    expect(fixture.nativeElement.textContent).not.toContain('sql secreto');
  });

  it('distingue la falta de permiso de consulta', async () => {
    const fixture = await create();
    submit(fixture);
    answer(fixture, {}, 403);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent)
      .toContain('No tienes permiso para consultar actividades.');
  });

  it('descarta una respuesta anterior cuando cambian los filtros', async () => {
    const fixture = await create();
    submit(fixture);
    const previous = controller.expectOne(request => request.url === '/api/activities');
    const date = fixture.nativeElement.querySelector('#activity-date') as HTMLInputElement;
    date.value = '2024-05-02';
    date.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('p[role="status"]')).toBeNull();
    expect(previous.cancelled).toBe(true);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-table')).toBeNull();
  });
});
