import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ActivitiesHome } from './activities-home';

const catalogs = { success: true, message: '', data: {
  categories: [{ value: '-100', text: 'Todas' }], types: [{ value: 'CLASE', text: 'CLASE' }],
  sectors: [{ value: 'TODOS', text: 'Todos' }, { value: 'Torre', text: 'TORRE' }],
  locations: [{ value: 'TODAS', text: 'Todas' }, { value: 'A1', text: 'A1' }],
} };
const row = { id: 7, title: 'Seminario', course: null, professor: 'Ana', category: 'DOCENCIA',
  type: 'CLASE', date: '01/05/2024', start: '09:00', end: '10:00', studentType: null,
  modality: null, promotion: null, rooms: 'Sala 1', published: true, suspended: false };

describe('paridad de filtros del calendario', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  /** Crea la pantalla con la sonda de origen en 404 y resuelve los catálogos legados. */
  async function create(): Promise<ComponentFixture<ActivitiesHome>> {
    const fixture = TestBed.createComponent(ActivitiesHome);
    fixture.detectChanges();
    controller.expectOne(request => request.url === '/api/activities/dedicated/catalogs')
      .flush({}, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    controller.expectOne(request => request.url === '/api/activities/catalogs').flush(catalogs);
    fixture.detectChanges();
    return fixture;
  }

  /** Envía el formulario de filtros por su evento público de Angular. */
  function submit(fixture: ComponentFixture<ActivitiesHome>): void {
    fixture.debugElement.query(By.css('form[data-form="filters"]')).triggerEventHandler('ngSubmit');
    fixture.detectChanges();
  }

  it('recarga las ubicaciones cuando cambia el sector', async () => {
    const fixture = await create();
    fixture.componentInstance.form.controls.sector.setValue('Torre');
    fixture.detectChanges();
    const request = controller.expectOne(item => item.url === '/api/activities/catalogs');
    expect(request.request.params.get('sector')).toBe('Torre');
    request.flush(catalogs);
  });

  it('descarta un detalle que llega después de cambiar los filtros', async () => {
    const fixture = await create();
    (fixture.nativeElement.querySelector('[data-view="day"]') as HTMLButtonElement).click();
    submit(fixture);
    controller.expectOne(request => request.url === '/api/activities')
      .flush({ success: true, message: '', data: [row] });
    await fixture.whenStable();
    fixture.detectChanges();

    (fixture.debugElement.query(By.css('[aria-label="Ver detalle de Seminario"]')).nativeElement as HTMLButtonElement).click();
    const pendingDetail = controller.expectOne('/api/activities/7');
    const date = fixture.nativeElement.querySelector('#activity-date') as HTMLInputElement;
    date.value = '2024-05-02';
    date.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    pendingDetail.flush({ success: true, message: '', data: {
      id: 7, title: 'Seminario', description: 'Detalle obsoleto', courseCode: 'ICI', section: '1',
      module: 'M1', period: '2024', type: 'CLASE', date: '01/05/2024', start: '09:00', end: '10:00',
      rooms: 'Sala 1', published: true,
    } });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[aria-label="Detalle de actividad"]')).toBeNull();
  });
});
