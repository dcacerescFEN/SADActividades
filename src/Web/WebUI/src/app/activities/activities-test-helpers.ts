import type { HttpRequest } from '@angular/common/http';
import type { HttpTestingController } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ActivitiesHome } from './activities-home';

/** Base de las lecturas y escrituras de ensayo; el origen dedicado nunca usa las rutas legadas. */
export const DEDICATED = '/api/activities/dedicated';

export const legacyCatalogs = { success: true, message: '', data: {
  categories: [{ value: '-100', text: 'Todas' }], types: [{ value: 'SEMINARIO', text: 'SEMINARIO' }],
  sectors: [{ value: 'TODOS', text: 'Todos' }], locations: [{ value: 'TODAS', text: 'Todas' }],
} };
export const dedicatedCatalogs = { success: true, message: '', data: {
  categories: [{ value: '1', text: 'Docentes' }, { value: '0', text: 'No docentes' }, { value: '-100', text: 'Todas' }],
  types: [{ value: 'SEMINARIO', text: 'SEMINARIO' }, { value: 'CLASE', text: 'CLASE' }],
  sectors: [{ value: 'TODOS', text: 'Todos' }, { value: 'TORRE', text: 'TORRE' }],
  locations: [{ value: 'TODAS', text: 'Todas' }, { value: 'A1', text: 'A1' }],
} };
export const legacyRow = { id: 7, title: 'Seminario', course: null, professor: 'Ana', category: 'DOCENCIA',
  type: 'SEMINARIO', date: '02/05/2024', start: '09:00', end: '10:00', rooms: 'Sala 1', published: true,
  suspended: false };
export const legacyDetail = { id: 7, title: 'Seminario', description: 'Descripción legada', courseCode: '',
  section: '', module: '', period: '', type: 'SEMINARIO', date: '02/05/2024', start: '09:00', end: '10:00',
  rooms: 'Sala 1', published: true };
export const dedicatedRow = { id: '7', legacyFolio: 120, title: 'Seminario', type: 'SEMINARIO', category: 'DOCENCIA',
  course: 'ICI', section: '1', date: '02/05/2024', start: '09:00', end: '10:00', rooms: 'Sala 1', published: true,
  suspended: false };
export const activityVersion = 'YWN0aXZpdHkx';
export const occurrenceVersion = 'b2NjdXJyZW5jZTE=';
export const dedicatedDetail = { activity: dedicatedRow, description: 'Descripción dedicada', period: '2024',
  activityRowVersion: activityVersion, occurrenceRowVersion: occurrenceVersion };
export const day = '2024-05-02';
export const envelope = (data: unknown) => ({ success: true, message: '', data });

/** Rutas legadas: nunca deben usarse cuando la pantalla eligió el origen dedicado. */
export function isLegacy(url: string): boolean {
  return url === '/api/activities' || (url.startsWith('/api/activities/') && !url.startsWith(DEDICATED));
}

/** Sonda de capacidad de escritura: un POST rechazado por validación no crea nada. */
export function isWriteProbe(request: HttpRequest<unknown>): boolean {
  return request.method === 'POST' && request.url === `${DEDICATED}/teaching`;
}

/** Crea la pantalla sin resolver la sonda de origen. */
export function open(): ComponentFixture<ActivitiesHome> {
  const fixture = TestBed.createComponent(ActivitiesHome);
  fixture.detectChanges();
  return fixture;
}

/**
 * Deja correr las promesas encadenadas de la pantalla: cada lectura resuelve un observable
 * y la continuación de la cadena corre en microtareas posteriores.
 */
export async function settle(fixture: ComponentFixture<ActivitiesHome>): Promise<void> {
  await new Promise<void>(resolve => { setTimeout(() => resolve(), 0); });
  fixture.detectChanges();
}

/** Responde la sonda de origen con el estado indicado. */
export function probe(controller: HttpTestingController, fixture: ComponentFixture<ActivitiesHome>,
  status = 200): void {
  controller.expectOne(request => request.url === `${DEDICATED}/catalogs`).flush(
    status === 200 ? dedicatedCatalogs : {},
    { status, statusText: status === 200 ? 'OK' : 'Not Found' },
  );
  fixture.detectChanges();
}

/**
 * Responde la sonda de capacidad de escritura cuando la pantalla la emitió. El 400 por
 * defecto confirma la ruta sin crear ninguna actividad.
 */
export function probeWrites(controller: HttpTestingController, status = 400): void {
  for (const request of controller.match(isWriteProbe)) {
    request.flush({}, {
      status,
      statusText: status === 400 ? 'Bad Request' : status === 404 ? 'Not Found' : 'Error',
    });
  }
}

/**
 * Crea la pantalla con la sonda de origen dedicada ya resuelta. La sonda de escritura se
 * responde con 400 por defecto, que confirma las rutas de alta sin crear ninguna actividad.
 */
export async function dedicated(controller: HttpTestingController,
  writes = 400): Promise<ComponentFixture<ActivitiesHome>> {
  const fixture = open();
  probe(controller, fixture);
  await settle(fixture);
  probeWrites(controller, writes);
  await settle(fixture);
  return fixture;
}

/** Crea la pantalla y resuelve la sonda con 404 más los catálogos legados. */
export async function legacy(controller: HttpTestingController): Promise<ComponentFixture<ActivitiesHome>> {
  const fixture = open();
  probe(controller, fixture, 404);
  await settle(fixture);
  controller.expectOne(request => request.url === '/api/activities/catalogs').flush(legacyCatalogs);
  await settle(fixture);
  return fixture;
}

/** Envía un formulario por su evento público de Angular. */
export function submit(fixture: ComponentFixture<ActivitiesHome>, form: 'filters' | 'activity'): void {
  fixture.debugElement.query(By.css(`form[data-form="${form}"]`)).triggerEventHandler('ngSubmit');
  fixture.detectChanges();
}

/** Consulta la agenda del día indicado y responde con las filas recibidas. */
export async function loadDay(controller: HttpTestingController, fixture: ComponentFixture<ActivitiesHome>,
  url: string, rows: object[]): Promise<void> {
  fixture.componentInstance.form.patchValue({ date: day });
  (fixture.nativeElement.querySelector('[data-view="day"]') as HTMLButtonElement).click();
  fixture.detectChanges();
  submit(fixture, 'filters');
  controller.expectOne(request => request.url === url && request.params.get('date') === day)
    .flush(envelope(rows));
  await settle(fixture);
}

/** Comprueba que no haya quedado abierta ninguna petición legada. */
export function expectNoLegacy(controller: HttpTestingController): void {
  controller.expectNone(request => isLegacy(request.url));
}
