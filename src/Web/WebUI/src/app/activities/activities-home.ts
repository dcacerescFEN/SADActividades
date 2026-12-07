import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { NgSelectModule } from '@ng-select/ng-select';
import { debounceTime, firstValueFrom, forkJoin, map, type Subscription } from 'rxjs';
import { Table, type TableAction, type TableColumn } from '../shared/components/table';
import { ActivityRoomAssignment, type RoomAssignmentTarget } from './activity-room-assignment';
import { ActivityAudit } from './activity-audit';
import { ActivityBulkDeletion } from './activity-bulk-deletion';
import { RoomProgramming } from './room-programming';
import { AuthService } from '../core/auth/auth-service';
import {
  SEARCH_DEBOUNCE_MS, filterActivities, normalizeText, sortActivities, type ActivitySortDirection,
  type ActivitySortKey,
} from './activity-search-sort';

interface ApiResponse<T> { success: boolean; message: string; data: T; }
interface Option { value: string; text: string; }
interface Catalogs { categories: Option[]; types: Option[]; sectors: Option[]; locations: Option[]; }
interface AcademicOption { id: string; name: string; period?: string; course?: string; section?: string; }
interface CreateRoomOption { id: string; name: string; sector: string; active: boolean; available: boolean; canAssign: boolean; isHybrid: boolean; }
interface ModuleOption { code: string; start: string; end: string; }
interface LoanUserOption { username: string; name: string; }

/** Base de las lecturas y escrituras de ensayo; el origen dedicado nunca usa las rutas legadas. */
const DEDICATED = '/api/activities/dedicated';

/** Origen de datos de la pantalla: se elige una sola vez por sesión y no se mezcla. */
type ActivitySource = 'unknown' | 'legacy' | 'dedicated';

interface ActivityRow {
  id: number | string; title: string; course?: string | null; section?: string | null;
  professor?: string | null; category: string; type: string; date: string | null; start: string | null;
  end: string | null; rooms: string | null; published: boolean; suspended: boolean;
  legacyFolio?: number | null;
  module?: string | null; postgraduateStudentType?: string | null; postgraduateModality?: string | null;
  postgraduateCohort?: string | null;
}

/** Capacidad de escritura del origen dedicado, sondeada una sola vez por sesión de pantalla. */
type WriteCapability = 'unknown' | 'available' | 'unavailable';

type ActivityView = 'week' | 'day';
interface ActivityDay { date: string; rows: ActivityRow[]; }

function calendarDates(date: string, view: ActivityView): string[] {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(date)) return [];
  const anchor = new Date(`${date}T00:00:00Z`);
  if (Number.isNaN(anchor.getTime()) || anchor.toISOString().slice(0, 10) !== date) return [];
  if (view === 'day') return [date];

  // Calcular lunes a domingo en UTC evita saltos por horario de verano.
  anchor.setUTCDate(anchor.getUTCDate() - (anchor.getUTCDay() + 6) % 7);
  return Array.from({ length: 7 }, (_, offset) => {
    const day = new Date(anchor);
    day.setUTCDate(day.getUTCDate() + offset);
    return day.toISOString().split('T')[0];
  });
}

/** Detalle legado de solo lectura, que no publica versiones de fila. */
interface ActivityDetail {
  id: number; title: string; description: string; courseCode: string; section: string; module: string;
  period: string; type: string; date: string | null; start: string | null; end: string | null;
  rooms: string | null; published: boolean;
}

/** Detalle dedicado: única lectura que publica las versiones que la edición exige devolver. */
interface DedicatedActivityDetail {
  activity: ActivityRow;
  description: string | null;
  period: string | null;
  activityRowVersion?: string | null;
  occurrenceRowVersion?: string | null;
  loanUsername?: string | null;
}

/** Resultado del alta dedicada; el identificador creado es el de la ocurrencia. */
interface CreateActivityResult {
  outcome: string;
  activity: DedicatedActivityDetail | null;
  /** Identificadores de la serie en orden cronológico; solo confirman el alta. */
  occurrenceIds?: string[] | null;
}

/** Resultado del cambio de suspensión; `Unchanged` no escribe ni audita. */
interface ChangeSuspensionResult {
  outcome: string;
  activity: DedicatedActivityDetail | null;
}

/** Confirmación pendiente del cambio de suspensión de una ocurrencia concreta. */
interface SuspensionPrompt {
  id: string; title: string; date: string | null; suspended: boolean;
  /** Categoría persistida leída en el detalle: decide la ruta y no viaja en el cuerpo. */
  category: string;
}

/**
 * Confirmación pendiente de la baja lógica de una ocurrencia concreta: la identidad y la
 * categoría se capturan al abrir el diálogo y nunca se releen al confirmar.
 */
interface DeletionPrompt {
  id: string; title: string; date: string | null; start: string | null; end: string | null;
  /** Categoría persistida leída en el detalle: elige el segmento de la ruta de baja. */
  category: string;
}

/** Panel de detalle común a los dos orígenes. */
interface DetailPanel {
  id: string; title: string; description: string; type: string; courseCode: string; section: string;
  period: string; date: string | null; start: string | null; end: string | null; rooms: string | null;
  published: boolean; category: string; activityRowVersion: string; occurrenceRowVersion: string;
}

type FormMode = 'closed' | 'create' | 'edit';
interface ActivityFormValue {
  category: string; type: string; title: string; description: string; published: boolean; date: string;
  start: string; end: string; period: string; course: string; section: string; repeatUntil: string;
}
interface RowVersions { activity: string; occurrence: string; }

/** Tope propio de la migración: ninguna serie semanal supera esta cantidad de ocurrencias. */
const MAX_WEEKLY_OCCURRENCES = 52;
const DAY_MS = 24 * 60 * 60 * 1000;

/**
 * Interpreta una fecha civil AAAA-MM-DD en milisegundos UTC; devuelve nulo si el texto no es
 * una fecha real, igual que la validación de la consulta del calendario.
 */
function civilDate(value: string): number | null {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return null;
  const time = Date.parse(`${value}T00:00:00Z`);
  if (Number.isNaN(time)) return null;
  return new Date(time).toISOString().slice(0, 10) === value ? time : null;
}

/**
 * Ocurrencias de una serie semanal con límite inclusivo: nulo cuando alguna fecha no es
 * válida y cero cuando el límite es anterior al inicio.
 */
function weeklyOccurrences(start: string, limit: string): number | null {
  const from = civilDate(start);
  const to = civilDate(limit);
  if (from === null || to === null) return null;
  if (to < from) return 0;
  return Math.floor((to - from) / (7 * DAY_MS)) + 1;
}

/** Convierte la fecha dd/MM/yyyy del contrato dedicado al formato del input date. */
function isoDate(display: string | null | undefined): string {
  const match = /^(\d{2})\/(\d{2})\/(\d{4})$/.exec(display ?? '');
  return match ? `${match[3]}-${match[2]}-${match[1]}` : '';
}

/** Normaliza un texto opcional al valor nulo que el contrato dedicado espera. */
function nullable(value: string): string | null {
  const trimmed = value.trim();
  return trimmed === '' ? null : trimmed;
}

/**
 * Una actividad solo puede editarse cuando su clasificación persistida es verificada: sin
 * clasificación ninguna de las dos rutas de edición la autoriza.
 */
function hasVerifiedClassification(category: string | null | undefined): boolean {
  return category === 'DOCENCIA' || category === 'OTRO';
}

/** Traduce el detalle legado al panel común sin alterar cómo se muestra. */
function legacyPanel(detail: ActivityDetail): DetailPanel {
  return {
    id: String(detail.id), title: detail.title, description: detail.description, type: detail.type,
    courseCode: detail.courseCode, section: detail.section, period: detail.period, date: detail.date,
    start: detail.start, end: detail.end, rooms: detail.rooms, published: detail.published, category: '',
    activityRowVersion: '', occurrenceRowVersion: '',
  };
}

/** Traduce el detalle dedicado al panel común conservando sus versiones de fila. */
function dedicatedPanel(detail: DedicatedActivityDetail): DetailPanel {
  const row = detail.activity;
  return {
    id: String(row.id), title: row.title, description: detail.description ?? '', type: row.type,
    courseCode: row.course ?? '', section: row.section ?? '', period: detail.period ?? '', date: row.date,
    start: row.start, end: row.end, rooms: row.rooms, published: row.published,
    category: row.category, activityRowVersion: detail.activityRowVersion ?? '',
    occurrenceRowVersion: detail.occurrenceRowVersion ?? '',
  };
}

@Component({
  selector: 'app-activities-home',
  imports: [DatePipe, ReactiveFormsModule, NgSelectModule, Table, ActivityRoomAssignment, ActivityAudit, ActivityBulkDeletion, RoomProgramming],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page-header"><h1 class="page-title">Calendario de Actividades</h1><p class="page-subtitle">Consulta de actividades docentes y no docentes.</p></div>
    @if (canCreate() || canBulkDelete()) {
      <div class="d-flex justify-content-end gap-2 mb-3">
        @if (canBulkDelete()) {
          <button type="button" class="btn btn-outline-danger" (click)="bulkDeletionOpen.set(true)">Baja múltiple</button>
        }
        @if (canCreate()) {
          <button type="button" class="btn btn-create" data-action="create" (click)="openCreateForm()"><i class="bi bi-plus-circle me-1" aria-hidden="true"></i>Nueva actividad</button>
        }
      </div>
    }
    @if (bulkDeletionOpen()) {
      <app-activity-bulk-deletion [date]="form.controls.date.value" (closed)="bulkDeletionOpen.set(false)"
        (completed)="refreshAfterBulkDeletion()" />
    }
    @if (isDedicated()) {
      <div class="d-flex justify-content-end mb-3 d-print-none">
        <button type="button" class="btn btn-outline-primary" (click)="programmingOpen.set(true)">Programación de salas</button>
      </div>
      @if (programmingOpen()) {
        <app-room-programming [date]="form.controls.date.value" [sector]="form.controls.sector.value"
          (closed)="programmingOpen.set(false)" />
      }
    }
    @if (suspensionPrompt(); as prompt) {
      <section class="form-section" role="dialog" aria-modal="true" aria-labelledby="suspension-heading" data-suspension-dialog>
        <h2 id="suspension-heading" class="section-title">{{ prompt.suspended ? 'Suspender ocurrencia' : 'Reactivar ocurrencia' }}</h2>
        <p>{{ prompt.suspended ? 'Se va a suspender' : 'Se va a reactivar' }} «{{ prompt.title }}» del {{ prompt.date || '—' }}. Solo cambia esa ocurrencia: el resto de la serie y la actividad no se modifican.</p>
        <div class="d-flex justify-content-end gap-2">
          <button type="button" class="btn btn-clear" data-action="cancel-suspension" (click)="cancelSuspension()"><i class="bi bi-x-circle me-1" aria-hidden="true"></i>Cancelar</button>
          <button type="button" class="btn btn-save" data-action="confirm-suspension" [disabled]="savingSuspension()" (click)="submitSuspension()"><i class="bi bi-save me-1" aria-hidden="true"></i>{{ prompt.suspended ? 'Suspender' : 'Reactivar' }}</button>
        </div>
      </section>
    }
    @if (deletionPrompt(); as prompt) {
      <section class="form-section" role="dialog" aria-modal="true" aria-labelledby="deletion-heading" data-deletion-dialog>
        <h2 id="deletion-heading" class="section-title">Eliminar ocurrencia</h2>
        <p>Se va a eliminar «{{ prompt.title }}» del {{ prompt.date || '—' }}@if (prompt.start && prompt.end) {, de {{ prompt.start }} a {{ prompt.end }}}.</p>
        <p>Solo se da de baja esa ocurrencia: los datos se conservan para la auditoría y el resto de la serie semanal no se modifica.</p>
        <div class="d-flex justify-content-end gap-2">
          <button type="button" class="btn btn-clear" data-action="cancel-deletion" (click)="cancelDeletion()"><i class="bi bi-x-circle me-1" aria-hidden="true"></i>Cancelar</button>
          <button type="button" class="btn btn-save" data-action="confirm-deletion" [disabled]="savingDeletion()" (click)="submitDeletion()"><i class="bi bi-trash me-1" aria-hidden="true"></i>Eliminar</button>
        </div>
      </section>
    }
    @if (formMode() !== 'closed') {
      <section class="form-section" aria-labelledby="activity-form-heading">
        <h2 id="activity-form-heading" class="section-title">{{ formMode() === 'edit' ? 'Editar actividad' : 'Nueva actividad' }}</h2>
        <form [formGroup]="activityForm" (ngSubmit)="save()" data-form="activity" novalidate>
          <div class="activity-form-grid">
            <div class="ng-select-container-custom"><label class="floating-label" for="activity-form-category">Categoría</label><ng-select id="activity-form-category" class="ng-select-custom" formControlName="category" [items]="formMode() === 'create' ? createCategories() : categoryOptions" bindLabel="text" bindValue="value" [searchable]="true" [clearable]="false" appendTo="body" /></div>
            <div class="ng-select-container-custom"><label class="floating-label" for="activity-form-type">Tipo</label><ng-select id="activity-form-type" class="ng-select-custom" formControlName="type" [items]="catalogs().types" bindLabel="text" bindValue="value" [searchable]="true" [clearable]="false" appendTo="body" /></div>
            <div class="form-floating"><input id="activity-form-title" class="form-control" type="text" placeholder="Título" formControlName="title" maxlength="200"><label for="activity-form-title">Título</label></div>
            <div class="form-floating"><input id="activity-form-date" class="form-control" type="date" placeholder="Fecha" formControlName="date"><label for="activity-form-date">Fecha</label></div>
            <div class="form-floating"><input id="activity-form-start" class="form-control" type="time" placeholder="Hora de inicio" formControlName="start"><label for="activity-form-start">Hora de inicio</label></div>
            <div class="form-floating"><input id="activity-form-end" class="form-control" type="time" placeholder="Hora de fin" formControlName="end"><label for="activity-form-end">Hora de fin</label></div>
            <div class="ng-select-container-custom">
              <label class="floating-label" for="activity-form-module">Módulo horario</label>
              <ng-select class="ng-select-custom" labelForId="activity-form-module" [items]="modules()" bindLabel="label"
                bindValue="code" [formControl]="moduleSelection" (open)="loadScheduleOptions()" (change)="selectModule($event)"
                [searchable]="true" appendTo="body" />
            </div>
            <div class="ng-select-container-custom">
              <label class="floating-label" for="activity-form-loan">Usuario de préstamo</label>
              <ng-select class="ng-select-custom" labelForId="activity-form-loan" [items]="loanUsers()" bindLabel="name"
                bindValue="username" [formControl]="loanSelection" (open)="loadScheduleOptions()"
                (search)="loadScheduleOptions($event.term)" [searchable]="true" appendTo="body" />
            </div>
            @if (formMode() === 'create') {
              <div>
                <div class="form-floating"><input id="activity-form-repeat-until" class="form-control" type="date" placeholder="Repetir hasta" formControlName="repeatUntil" aria-describedby="activity-form-repeat-help"><label for="activity-form-repeat-until">Repetir hasta</label></div>
                <p id="activity-form-repeat-help" class="form-text small mt-1 mb-0">Opcional: repite la actividad cada 7 días hasta esa fecha, inclusive, con un máximo de 52 ocurrencias. Editar o suspender afecta solo una ocurrencia.</p>
                @if (repeatError()) { <p class="text-danger small mb-0" role="alert" data-repeat-error>{{ repeatError() }}</p> }
              </div>
            }
            @if (formTeaching()) {
              @if (formMode() === 'create') {
                <div class="ng-select-container-custom">
                  <label class="floating-label" for="activity-form-course">Período, curso y sección</label>
                  <ng-select class="ng-select-custom" labelForId="activity-form-course" [items]="courses()" bindLabel="name"
                    [formControl]="courseSelection" (open)="searchAcademic('courses', '')" (search)="searchAcademic('courses', $event.term)"
                    (change)="selectCourse($event)" [searchable]="true" appendTo="body" />
                </div>
                <div class="ng-select-container-custom">
                  <label class="floating-label" for="activity-form-professors">Profesores</label>
                  <ng-select class="ng-select-custom" labelForId="activity-form-professors" [items]="professors()" bindLabel="name" bindValue="id"
                    [formControl]="professorSelection" [multiple]="true" (open)="searchAcademic('professors', '')"
                    (search)="searchAcademic('professors', $event.term)" [searchable]="true" appendTo="body" />
                </div>
              } @else {
                <div class="form-floating"><input id="activity-form-period" class="form-control" type="text" placeholder="Período" formControlName="period" readonly><label for="activity-form-period">Período</label></div>
                <div class="form-floating"><input id="activity-form-course" class="form-control" type="text" placeholder="Curso" formControlName="course" readonly><label for="activity-form-course">Curso</label></div>
                <div class="form-floating"><input id="activity-form-section" class="form-control" type="text" placeholder="Sección" formControlName="section" readonly><label for="activity-form-section">Sección</label></div>
              }
            }
            @if (formMode() === 'create' && canAssignRooms()) {
              <div class="ng-select-container-custom activity-form-wide">
                <label class="floating-label" for="activity-form-rooms">Salas</label>
                <ng-select class="ng-select-custom" labelForId="activity-form-rooms" [items]="createRooms()"
                  bindLabel="label" bindValue="id" [formControl]="roomSelection" [multiple]="true" [searchable]="true"
                  (open)="loadCreateRooms()" appendTo="body" />
              </div>
            }
            @if (catalogError()) { <p class="text-danger small mb-0" role="alert">{{ catalogError() }}</p> }
            <div class="form-floating activity-form-wide"><textarea id="activity-form-description" class="form-control" placeholder="Descripción" formControlName="description" maxlength="1000"></textarea><label for="activity-form-description">Descripción</label></div>
            <div class="form-check activity-form-check"><input id="activity-form-published" class="form-check-input" type="checkbox" formControlName="published"><label class="form-check-label" for="activity-form-published">Publicada</label></div>
          </div>
          <div class="d-flex justify-content-end gap-2 mt-3">
            <button type="button" class="btn btn-clear" data-action="cancel" (click)="closeForm()"><i class="bi bi-x-circle me-1" aria-hidden="true"></i>Cancelar</button>
            <button type="submit" class="btn btn-create" data-action="save" [disabled]="saving()"><i class="bi bi-save me-1" aria-hidden="true"></i>{{ saving() ? 'Guardando…' : 'Guardar' }}</button>
          </div>
          @if (formError()) { <div class="alert alert-danger mt-3" role="alert" data-form-error>{{ formError() }}</div> }
        </form>
      </section>
    }
    <div class="btn-group mb-3" role="group" aria-label="Vista de actividades">
      <button type="button" class="btn btn-outline-primary" data-view="week" [class.active]="view() === 'week'" [attr.aria-pressed]="view() === 'week'" (click)="selectView('week')">Calendario semanal</button>
      <button type="button" class="btn btn-outline-primary" data-view="day" [class.active]="view() === 'day'" [attr.aria-pressed]="view() === 'day'" (click)="selectView('day')">Agenda diaria</button>
    </div>
    <section class="form-section" aria-labelledby="filters-title"><h2 id="filters-title" class="section-title">Filtros</h2>
      <form [formGroup]="form" (ngSubmit)="loadActivities()" data-form="filters" class="filters-grid">
        <div class="form-floating"><input id="activity-date" class="form-control" type="date" placeholder="Fecha" formControlName="date"><label for="activity-date">Fecha</label></div>
        <div class="ng-select-container-custom"><label class="floating-label" for="activity-category">Categoría</label><ng-select id="activity-category" class="ng-select-custom" formControlName="category" [items]="catalogs().categories" bindLabel="text" bindValue="value" [searchable]="true" [clearable]="false" appendTo="body" /></div>
        <div class="ng-select-container-custom"><label class="floating-label" for="activity-sector">Sector</label><ng-select id="activity-sector" class="ng-select-custom" formControlName="sector" [items]="catalogs().sectors" bindLabel="text" bindValue="value" [searchable]="true" [clearable]="false" appendTo="body" /></div>
        <div class="ng-select-container-custom"><label class="floating-label" for="activity-location">Ubicación</label><ng-select id="activity-location" class="ng-select-custom" formControlName="location" [items]="catalogs().locations" bindLabel="text" bindValue="value" [searchable]="true" [clearable]="false" appendTo="body" /></div>
        <button type="submit" class="btn-search" [disabled]="loading()">{{ loading() ? 'Cargando…' : 'Consultar' }}</button>
      </form>
    </section>
    @if (isDedicated()) {
      <section class="form-section" aria-labelledby="browse-heading">
        <h2 id="browse-heading" class="section-title">Buscar y ordenar</h2>
        <div class="browse-grid">
          <div class="form-floating"><input id="activity-search" class="form-control" type="text" placeholder="Buscar" [formControl]="viewForm.controls.term" aria-describedby="activity-match-status"><label for="activity-search">Buscar actividad</label></div>
          <div class="ng-select-container-custom"><label class="floating-label" for="activity-sort">Ordenar por</label><ng-select id="activity-sort" class="ng-select-custom" [formControl]="viewForm.controls.sort" [items]="sortOptions" bindLabel="text" bindValue="value" [searchable]="true" [clearable]="false" appendTo="body" /></div>
          <button type="button" class="btn btn-clear" data-action="sort-direction" [attr.data-sort-direction]="sortDirection()" [attr.title]="sortDirectionLabel()" [attr.aria-label]="sortDirectionLabel()" (click)="toggleSortDirection()"><i class="bi" [class]="'bi ' + sortDirectionIcon()" aria-hidden="true"></i></button>
        </div>
        <p id="activity-match-status" class="small text-body-secondary mt-2 mb-0" role="status" data-match-status>{{ matchStatus() }}</p>
      </section>
    }
    @if (loading()) { <p role="status">Cargando actividades…</p> }
    @if (error()) { <div role="alert" class="alert">{{ error() }}</div> }
    @if (notice()) { <div role="status" class="alert alert-info" data-suspension-notice>{{ notice() }}</div> }
    @if (view() === 'week' && days().length) {
      <section class="form-section" aria-labelledby="week-heading">
        <h2 id="week-heading" class="section-title">Actividades de la semana</h2>
        <div class="week-grid">
          @for (day of visibleDays(); track day.date) {
            <article class="week-day border rounded p-2">
              <h3 class="h6">
                <button type="button" class="btn btn-link p-0 text-start" (click)="selectView('day', day.date)">
                  <time [attr.datetime]="day.date">{{ day.date | date:'EEEE d/M':'UTC' }}</time>
                </button>
              </h3>
              <ul class="list-unstyled mb-0">
                @for (item of day.rows; track $index) {
                  <li class="border-top py-2">
                    <span class="d-block small">{{ item.start || '—' }}–{{ item.end || '—' }}</span>
                    <button type="button" class="btn btn-link text-start p-0" (click)="openDetail(item.id)">{{ item.title }}</button>
                    @if (item.rooms) { <span class="d-block small">{{ item.rooms }}</span> }
                    @if (item.suspended) { <span class="badge text-bg-warning">Suspendida</span> }
                  </li>
                } @empty { <li class="small text-body-secondary">Sin actividades</li> }
              </ul>
            </article>
          }
        </div>
        <p class="mt-3 mb-0" data-counters>{{ weekCounter() }}</p>
        @if (searchFilteredOut()) { <p class="mb-0" role="status" data-search-empty>Ninguna actividad de la semana coincide con la búsqueda.</p> }
      </section>
    } @else if (view() === 'day' && days().length) {
      @if (visibleDays()[0].rows.length) {
        <section class="form-section"><h2 class="section-title">Actividades del día</h2><app-table [rows]="visibleDays()[0].rows" [columns]="columns()" (actionEvent)="handleAction($event)" /><p data-counters>{{ dayCounter() }}</p></section>
      } @else if (days()[0].rows.length) {
        <section class="form-section"><h2 class="section-title">Actividades del día</h2><p role="status" data-search-empty>Ninguna actividad coincide con la búsqueda.</p><p data-counters>{{ dayCounter() }}</p></section>
      } @else { <p role="status">No hay actividades para este día.</p> }
    }
    @if (detail(); as item) {
      <aside class="detail-panel" aria-label="Detalle de actividad"><h2>{{ item.title }}</h2><p>{{ item.description || 'Sin descripción.' }}</p><dl><dt>Tipo</dt><dd>{{ item.type }}</dd><dt>Curso</dt><dd>{{ item.courseCode || '—' }} {{ item.section }}</dd><dt>Fecha y hora</dt><dd>{{ item.date || '—' }} {{ item.start || '' }}–{{ item.end || '' }}</dd><dt>Ubicación</dt><dd>{{ item.rooms || '—' }}</dd><dt>Publicada</dt><dd>{{ item.published ? 'Sí' : 'No' }}</dd></dl>
        @for (target of roomTargets(); track target.id) {
          <app-activity-room-assignment [target]="target" [canWrite]="writeCapability() === 'available'"
            (saved)="refreshRoomAssignment(target.id)" />
          @if (canReadAudit()) { <app-activity-audit [occurrenceId]="target.id" /> }
        }
        <button type="button" class="btn btn-clear" (click)="closeDetail()">Cerrar</button>
      </aside>
    }
  `,
  styles: `
    .filters-grid{display:grid;grid-template-columns:repeat(4,minmax(10rem,1fr)) auto;gap:1rem;align-items:end}
    .activity-form-grid{display:grid;grid-template-columns:repeat(3,minmax(12rem,1fr));gap:1rem;align-items:start}
    .activity-form-wide{grid-column:1/-1}
    .activity-form-wide textarea{min-height:7rem}
    .activity-form-check{align-self:end;padding-bottom:.9rem;margin-bottom:0}
    .browse-grid{display:grid;grid-template-columns:minmax(14rem,2fr) minmax(12rem,1fr) auto;gap:1rem;align-items:end}
    .week-grid{display:grid;grid-template-columns:repeat(7,minmax(0,1fr));gap:.5rem}
    .week-day{overflow-wrap:anywhere}
    .detail-panel{margin-top:1rem;padding:1rem;background:#fff;border:1px solid #ccd7e5}
    @media(max-width:900px){.filters-grid{grid-template-columns:1fr}.browse-grid{grid-template-columns:1fr}.activity-form-grid{grid-template-columns:1fr}.week-grid{grid-template-columns:repeat(auto-fit,minmax(10rem,1fr))}}
  `,
})
export class ActivitiesHome {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  readonly form = inject(FormBuilder).nonNullable.group({
    date: new Date().toISOString().slice(0, 10), category: '-100', sector: 'TODOS', location: 'TODAS',
  });
  // Controles del modo dedicado: buscar y ordenar solo sobre las filas ya cargadas.
  readonly viewForm = inject(FormBuilder).nonNullable.group({
    term: '',
    sort: 'start' as ActivitySortKey,
  });
  // Campos del alta y la edición de ensayo; la categoría solo elige la ruta y nunca viaja en el cuerpo.
  readonly activityForm = inject(FormBuilder).nonNullable.group({
    category: 'DOCENCIA',
    type: ['', Validators.required],
    title: ['', [Validators.required, Validators.maxLength(200)]],
    description: ['', Validators.maxLength(1000)],
    published: true,
    date: ['', Validators.required],
    start: ['', Validators.required],
    end: ['', Validators.required],
    period: '',
    course: '',
    section: '',
    // Límite inclusivo de una serie semanal; vacío crea una sola ocurrencia, como antes.
    repeatUntil: '',
  });
  protected readonly categoryOptions: Option[] = [
    { value: 'DOCENCIA', text: 'Docente' }, { value: 'OTRO', text: 'No docente' },
  ];
  private readonly pilot = computed(() => this.auth.activitiesPilot?.() ?? null);
  protected readonly createCategories = computed(() => this.categoryOptions.filter(
    option => this.allowedAction(option.value, 'CREATE')));
  // Columnas del calendario con la misma información y textos que la tabla anterior.
  protected readonly columns = computed<readonly TableColumn[]>(() => {
    const columns: TableColumn[] = [
      { key: 'title', name: 'Actividad' },
      { key: 'course', name: 'Curso' },
      { key: 'professor', name: 'Profesor' },
      { key: 'category', name: 'Categoría' },
      { key: 'type', name: 'Tipo' },
      { key: 'date', name: 'Fecha' },
      { key: 'schedule', name: 'Horario', format: row => {
        const activity = row as ActivityRow;
        return `${activity.start || '—'}–${activity.end || '—'}`;
      } },
      { key: 'rooms', name: 'Ubicación' },
      { key: 'published', name: 'Publicar', format: row => ((row as ActivityRow).published ? 'Sí' : 'No') },
      { key: 'suspended', name: 'Suspendida', format: row => ((row as ActivityRow).suspended ? 'Sí' : 'No') },
      {
        key: 'detail',
        name: 'Detalle',
        action: {
          icon: 'bi-info-circle',
          label: 'Ver detalle',
          actionKey: 'detail',
          iconOnly: true,
          ariaLabel: row => `Ver detalle de ${(row as ActivityRow).title}`,
        } satisfies TableAction,
      },
    ];
    if (this.days().some(day => day.rows.some(row => row.postgraduateStudentType || row.postgraduateModality || row.postgraduateCohort))) {
      columns.splice(3, 0, { key: 'postgraduateStudentType', name: 'Tipo alumno' },
        { key: 'postgraduateModality', name: 'Modalidad' }, { key: 'postgraduateCohort', name: 'Promoción' });
    }
    // La edición existe solo en el origen dedicado y solo para filas con clasificación
    // verificada: SIN_CLASIFICAR no está autorizada por ninguna ruta.
    if (this.source() !== 'dedicated' || (this.pilot() && this.writeCapability() !== 'available')) return columns;
    const editable: TableColumn[] = [...columns, {
      key: 'edit',
      name: 'Editar',
      action: {
        icon: 'bi-pencil',
        label: 'Editar',
        actionKey: 'edit',
        iconOnly: true,
        ariaLabel: row => `Editar ${(row as ActivityRow).title}`,
      } satisfies TableAction,
      actionVisible: row => this.allowedAction((row as ActivityRow).category, 'EDIT'),
    }];
    // La suspensión y la baja escriben: no se ofrecen mientras la ruta de escritura no esté habilitada.
    if (this.writeCapability() !== 'available') return editable;
    return [...editable, {
      key: 'suspension',
      name: 'Suspensión',
      action: {
        // El ícono y el texto siguen el estado vigente de la ocurrencia.
        icon: row => ((row as ActivityRow).suspended ? 'bi-play-circle' : 'bi-pause-circle'),
        label: row => ((row as ActivityRow).suspended ? 'Reactivar' : 'Suspender'),
        actionKey: 'suspension',
        iconOnly: true,
        ariaLabel: row => `${(row as ActivityRow).suspended ? 'Reactivar' : 'Suspender'} ${(row as ActivityRow).title}`,
      } satisfies TableAction,
      actionVisible: row => this.allowedAction((row as ActivityRow).category, 'EDIT', '_SUSPENSION_STATE'),
    }, {
      key: 'deletion',
      name: 'Eliminar',
      action: {
        icon: 'bi-trash',
        label: 'Eliminar',
        actionKey: 'deletion',
        iconOnly: true,
        ariaLabel: row => `Eliminar ${(row as ActivityRow).title}`,
      } satisfies TableAction,
      actionVisible: row => this.allowedAction((row as ActivityRow).category, 'DELETE'),
    }];
  });
  protected readonly catalogs = signal<Catalogs>({ categories: [{ value: '-100', text: 'Todas' }, { value: '1', text: 'Docentes' }, { value: '0', text: 'No docentes' }], types: [], sectors: [{ value: 'TODOS', text: 'Todos' }], locations: [{ value: 'TODAS', text: 'Todas' }] });
  protected readonly sortOptions: Option[] = [
    { value: 'start', text: 'Hora de inicio' },
    { value: 'title', text: 'Actividad' },
    { value: 'type', text: 'Tipo' },
    { value: 'category', text: 'Categoría' },
    { value: 'course', text: 'Curso' },
    { value: 'end', text: 'Hora de fin' },
  ];
  protected readonly source = signal<ActivitySource>('unknown');
  protected readonly writeCapability = signal<WriteCapability>('unknown');
  protected readonly canCreate = computed(() => this.source() === 'dedicated'
    && this.writeCapability() === 'available' && this.createCategories().length > 0);
  protected readonly bulkDeletionOpen = signal(false);
  protected readonly programmingOpen = signal(false);
  protected readonly canBulkDelete = computed(() => this.isDedicated() && this.writeCapability() === 'available'
    && (this.auth.hasPermission?.('ACTIVITY_DELETE_TEACHING_ACTIVITY')
      || this.auth.hasPermission?.('ACTIVITY_DELETE_NON_TEACHING_ACTIVITY')));
  protected readonly canReadAudit = computed(() => this.auth.hasPermission?.('ACTIVITY_VIEW_AUDIT') === true);
  protected readonly canAssignRooms = computed(() => [
    'ACTIVITY_EDIT_ROOM_ASSIGNMENT', 'ACTIVITY_EDIT_POSTGRADUATE_ROOM_ASSIGNMENT',
    'ACTIVITY_EDIT_GENESIS_ROOM_ASSIGNMENT', 'ACTIVITY_EDIT_UNDERGRADUATE_SPACE_ROOM_ASSIGNMENT',
  ].some(permission => this.auth.hasPermission?.(permission)));
  protected readonly courseSelection = new FormControl<AcademicOption | null>(null);
  protected readonly professorSelection = new FormControl<string[]>([], { nonNullable: true });
  protected readonly roomSelection = new FormControl<string[]>([], { nonNullable: true });
  protected readonly courses = signal<AcademicOption[]>([]);
  protected readonly professors = signal<AcademicOption[]>([]);
  protected readonly createRooms = signal<{ id: string; label: string }[]>([]);
  protected readonly moduleSelection = new FormControl<string | null>(null);
  protected readonly loanSelection = new FormControl<string | null>(null);
  protected readonly modules = signal<(ModuleOption & { label: string })[]>([]);
  protected readonly loanUsers = signal<LoanUserOption[]>([]);
  protected readonly catalogError = signal('');
  private readonly academicRequest = { courses: 0, professors: 0 };
  private scheduleRequest = 0;
  private originalModule: string | null = null;
  private originalLoanUser: string | null = null;
  private roomRequest = 0;
  protected readonly view = signal<ActivityView>('week');
  protected readonly days = signal<ActivityDay[]>([]);
  protected readonly weeklyTotal = computed(() => this.days().reduce((total, day) => total + day.rows.length, 0));
  // Búsqueda y ordenamiento elegidos por el operador; solo el modo dedicado los aplica.
  protected readonly searchTerm = signal('');
  protected readonly sortKey = signal<ActivitySortKey>('start');
  protected readonly sortDirection = signal<ActivitySortDirection>('asc');
  protected readonly isDedicated = computed(() => this.source() === 'dedicated');
  protected readonly roomTargets = computed<RoomAssignmentTarget[]>(() => {
    const item = this.detail();
    const date = isoDate(item?.date);
    return this.isDedicated() && item?.start && item.end && date && item.occurrenceRowVersion
      ? [{ id: item.id, date, start: item.start, end: item.end, occurrenceRowVersion: item.occurrenceRowVersion }]
      : [];
  });
  /**
   * Días que la pantalla muestra: en el origen dedicado se filtran y ordenan las filas ya
   * cargadas; el modo legado conserva exactamente las filas y el orden del servidor.
   */
  protected readonly visibleDays = computed<ActivityDay[]>(() => {
    if (!this.isDedicated()) return this.days();
    const term = this.searchTerm();
    const key = this.sortKey();
    const direction = this.sortDirection();
    return this.days().map(day => ({
      date: day.date,
      rows: [...sortActivities(filterActivities(day.rows, term), key, direction)],
    }));
  });
  protected readonly totalMatching = computed(
    () => this.visibleDays().reduce((total, day) => total + day.rows.length, 0));
  /** Conteo de coincidencias anunciado a lectores de pantalla. */
  protected readonly matchStatus = computed(
    () => `Mostrando ${this.totalMatching()} de ${this.weeklyTotal()} actividades cargadas.`);
  protected readonly sortDirectionLabel = computed(() => {
    const column = this.sortOptions.find(option => option.value === this.sortKey())?.text ?? 'Hora de inicio';
    return `Orden ${this.sortDirection() === 'asc' ? 'ascendente' : 'descendente'} por ${column}`;
  });
  protected readonly sortDirectionIcon = computed(
    () => this.sortDirection() === 'asc' ? 'bi-sort-up' : 'bi-sort-down');
  protected readonly searchFilteredOut = computed(() => this.isDedicated() && normalizeText(this.searchTerm()) !== ''
    && this.weeklyTotal() > 0 && this.totalMatching() === 0);
  protected readonly weekCounter = computed(() => this.isDedicated()
    ? `Total: ${this.weeklyTotal()} · Coincidencias: ${this.totalMatching()}`
    : `Total: ${this.weeklyTotal()}`);
  protected readonly dayCounter = computed(() => this.isDedicated()
    ? `Total: ${this.days()[0]?.rows.length ?? 0} · Coincidencias: ${this.visibleDays()[0]?.rows.length ?? 0}`
    : `Total: ${this.days()[0]?.rows.length ?? 0}`);
  protected readonly detail = signal<DetailPanel | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly formMode = signal<FormMode>('closed');
  protected readonly formTeaching = signal(false);
  protected readonly formError = signal('');
  // Error de la serie anunciado junto al campo «Repetir hasta», sin descartar lo ingresado.
  protected readonly repeatError = signal('');
  protected readonly saving = signal(false);
  private readonly editTarget = signal<string>('');
  private readonly rowVersions = signal<RowVersions>({ activity: '', occurrence: '' });
  // Confirmación pendiente del cambio de suspensión y versiones de la ocurrencia elegida.
  protected readonly suspensionPrompt = signal<SuspensionPrompt | null>(null);
  protected readonly savingSuspension = signal(false);
  // Aviso del cambio de suspensión, por ejemplo cuando repetir el estado no escribió nada.
  protected readonly notice = signal('');
  private readonly suspensionVersions = signal<RowVersions>({ activity: '', occurrence: '' });
  // Confirmación pendiente de la baja lógica y las dos versiones capturadas al abrirla.
  protected readonly deletionPrompt = signal<DeletionPrompt | null>(null);
  protected readonly savingDeletion = signal(false);
  private readonly deletionVersions = signal<RowVersions>({ activity: '', occurrence: '' });
  private listRequest?: Subscription;
  private listVersion = 0;
  private detailVersion = 0;
  private writeProbed = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.invalidateResults());
    // La búsqueda se aplica una sola vez por ráfaga de teclas y nunca emite peticiones.
    this.viewForm.controls.term.valueChanges.pipe(debounceTime(SEARCH_DEBOUNCE_MS), takeUntilDestroyed())
      .subscribe(term => this.searchTerm.set(term));
    this.viewForm.controls.sort.valueChanges.pipe(takeUntilDestroyed())
      .subscribe(key => this.sortKey.set(key));
    // Cambiar los filtros invalida filas, detalle y cualquier respuesta en curso.
    this.form.valueChanges.subscribe(() => this.invalidateResults());
    // Las ubicaciones dependen del sector elegido, igual que en el calendario legado.
    this.form.controls.sector.valueChanges.subscribe(() => void this.loadCatalogs());
    // En el alta, la categoría elegida decide qué campos de curso se muestran.
    this.activityForm.controls.category.valueChanges.subscribe(value => {
      if (this.formMode() === 'create') this.formTeaching.set(value === 'DOCENCIA');
    });
    // Corregir el límite retira el error anterior sin tocar los valores ingresados.
    this.activityForm.controls.repeatUntil.valueChanges.subscribe(() => this.repeatError.set(''));
    const { date, start, end } = this.activityForm.controls;
    for (const control of [date, start, end]) {
      control.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
        this.moduleSelection.setValue(null, { emitEvent: false });
        this.resetCreateRooms();
      });
    }
    // La sonda elige el origen una sola vez por sesión de pantalla; no se repite ni se mezcla.
    void this.selectSource();
  }

  /**
   * Sondea la ruta dedicada de catálogos: un 2xx habilita el origen dedicado y su respuesta
   * se reutiliza como catálogos; un 404 mantiene el camino legado. Cualquier otro fallo se
   * informa como error y no se sustituye por una lectura legada.
   */
  private async selectSource(): Promise<void> {
    try {
      const result = await firstValueFrom(this.http.get<ApiResponse<Catalogs>>(`${DEDICATED}/catalogs`, {
        params: { category: 'TODAS', sector: 'TODOS' },
      }));
      this.catalogs.set(result.data);
      this.source.set('dedicated');
      // La pantalla solo ofrece el alta si la ruta de escritura está realmente habilitada.
      const pilot = this.pilot();
      if (pilot) this.writeCapability.set(pilot.writes ? 'available' : 'unavailable');
      else void this.probeWriteCapability();
    } catch (error) {
      if (!this.pilot() && error instanceof HttpErrorResponse && error.status === 404) {
        this.source.set('legacy');
        await this.loadCatalogs();
        return;
      }
      this.source.set('unknown');
      this.error.set(error instanceof HttpErrorResponse && error.status === 403
        ? 'No tienes permiso para consultar actividades.'
        : 'No fue posible determinar el origen de datos de las actividades.');
    }
  }

  /**
   * Sondea la capacidad de escritura una sola vez por sesión de pantalla: un POST con cuerpo
   * inválido no crea nada y distingue la ruta deshabilitada (404) de la habilitada, que
   * responde 400 porque la validación rechaza el cuerpo vacío antes de tocar los datos.
   * Nunca cae al legado y nunca muestra texto del servidor.
   */
  private async probeWriteCapability(): Promise<void> {
    if (this.writeProbed) return;
    this.writeProbed = true;
    try {
      await firstValueFrom(this.http.post(`${DEDICATED}/teaching`, {}));
      this.writeCapability.set('available');
    } catch (error) {
      const status = error instanceof HttpErrorResponse ? error.status : 0;
      // Sin permiso de alta la acción se oculta, igual que una ruta deshabilitada.
      if (status === 404 || status === 403) {
        this.writeCapability.set('unavailable');
        return;
      }
      if (status === 0 || status >= 500) {
        this.writeCapability.set('unavailable');
        this.error.set('No fue posible verificar si el alta de actividades está habilitada.');
        return;
      }
      // Cualquier rechazo de validación confirma que la ruta de escritura existe.
      this.writeCapability.set('available');
    }
  }

  /** Abre el detalle cuando la tabla emite la acción de la fila. */
  protected handleAction(event: { id: string | number | null; actionKey: string }): void {
    if (event.id === null || event.id === undefined) return;
    if (event.actionKey === 'detail') { this.openDetail(event.id); return; }
    if (event.actionKey === 'edit' && this.source() === 'dedicated') void this.openEditForm(String(event.id));
    if (event.actionKey === 'suspension') void this.openSuspensionPrompt(event.id);
    if (event.actionKey === 'deletion') void this.openDeletionPrompt(event.id);
  }

  /** Delega la lectura del detalle según el origen elegido; nunca lo cambia. */
  protected openDetail(id: number | string): void {
    if (this.source() === 'dedicated') { void this.loadDedicatedDetail(String(id)); return; }
    if (typeof id === 'number') void this.loadDetail(id);
  }

  /** Cierra el panel de detalle descartando lecturas en curso. */
  protected closeDetail(): void {
    this.invalidateRequests();
    this.detail.set(null);
  }

  protected refreshRoomAssignment(id: string): void {
    if (this.detail()?.id !== id) return;
    this.loadActivities();
    void this.loadDedicatedDetail(id);
  }

  protected refreshAfterBulkDeletion(): void {
    this.detail.set(null);
    this.loadActivities();
  }

  protected async loadCatalogs(): Promise<void> {
    const source = this.source();
    if (source === 'unknown') return;
    const dedicated = source === 'dedicated';
    try {
      const result = await firstValueFrom(this.http.get<ApiResponse<Catalogs>>(
        dedicated ? `${DEDICATED}/catalogs` : '/api/activities/catalogs',
        { params: { category: dedicated ? this.catalogCategory() : 'TODAS', sector: this.form.controls.sector.value } },
      ));
      this.catalogs.set(result.data);
    } catch {
      this.error.set('No se pudieron cargar los filtros de actividades.');
    }
  }

  /** Categoría de catálogo del contrato dedicado, que no acepta los valores legados. */
  private catalogCategory(): string {
    switch (this.form.controls.category.value) {
      case '1': return 'DOCENCIA';
      case '0': return 'OTRO';
      default: return 'TODAS';
    }
  }

  /** Invierte el sentido del ordenamiento sin volver a consultar el calendario. */
  protected toggleSortDirection(): void {
    this.sortDirection.update(direction => direction === 'asc' ? 'desc' : 'asc');
  }

  protected selectView(view: ActivityView, date?: string): void {
    if (this.view() === view) return;
    const reload = this.loading() || this.days().length > 0;
    if (date) this.form.controls.date.setValue(date);
    this.view.set(view);
    if (reload) this.loadActivities();
  }

  protected loadActivities(): void {
    this.invalidateResults();
    if (this.source() === 'unknown') return;
    const { date: anchor, ...filters } = this.form.getRawValue();
    const dates = calendarDates(anchor, this.view());
    if (!dates.length) {
      this.error.set('Ingresá una fecha válida para consultar actividades.');
      return;
    }

    const version = this.listVersion;
    const url = this.source() === 'dedicated' ? DEDICATED : '/api/activities';
    this.loading.set(true);
    // Cada día conserva la semántica del procedimiento legado; no se renderizan semanas parciales.
    this.listRequest = forkJoin(dates.map(date => this.http.get<ApiResponse<ActivityRow[]>>(
      url, { params: { date, ...filters } },
    ).pipe(map(result => ({ date, rows: result.data }))))).subscribe({
      next: days => {
        if (version !== this.listVersion) return;
        this.days.set(days);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        if (version !== this.listVersion) return;
        this.error.set(error instanceof HttpErrorResponse && error.status === 403
          ? 'No tienes permiso para consultar actividades.' : 'No fue posible cargar las actividades.');
        this.loading.set(false);
      },
    });
  }

  /** Cancela y descarta cualquier lista o detalle en curso. */
  private invalidateRequests(): void {
    this.listRequest?.unsubscribe();
    this.listRequest = undefined;
    this.listVersion++;
    this.detailVersion++;
    this.loading.set(false);
  }

  private invalidateResults(): void {
    this.invalidateRequests();
    this.days.set([]);
    this.detail.set(null);
    this.programmingOpen.set(false);
    this.bulkDeletionOpen.set(false);
    this.error.set('');
    // Cambiar los filtros descarta las confirmaciones pendientes y sus versiones.
    this.closeSuspension();
    this.suspensionVersions.set({ activity: '', occurrence: '' });
    this.cancelDeletion();
    this.notice.set('');
    this.resetBrowse();
  }

  /**
   * Los filtros y el origen mandan: la búsqueda y el orden vuelven a su estado inicial. El
   * control de texto emite para que una ráfaga pendiente no reviva una búsqueda ya descartada.
   */
  private resetBrowse(): void {
    this.searchTerm.set('');
    this.sortKey.set('start');
    this.sortDirection.set('asc');
    this.viewForm.controls.sort.setValue('start');
    this.viewForm.controls.term.setValue('');
  }

  protected async loadDetail(id: number): Promise<void> {
    const version = ++this.detailVersion;
    try {
      const result = await firstValueFrom(this.http.get<ApiResponse<ActivityDetail>>(`/api/activities/${id}`));
      // Un detalle que llega tarde no reabre el panel sobre filtros ya cambiados.
      if (version !== this.detailVersion) return;
      this.detail.set(legacyPanel(result.data));
    } catch {
      if (version !== this.detailVersion) return;
      this.error.set('No fue posible cargar el detalle de la actividad.');
    }
  }

  protected async loadDedicatedDetail(id: string): Promise<void> {
    const version = ++this.detailVersion;
    try {
      const detail = await this.fetchDedicatedDetail(id);
      if (version !== this.detailVersion) return;
      if (!detail) { this.error.set('No fue posible cargar el detalle de la actividad.'); return; }
      this.detail.set(dedicatedPanel(detail));
    } catch {
      if (version !== this.detailVersion) return;
      this.error.set('No fue posible cargar el detalle de la actividad.');
    }
  }

  private async fetchDedicatedDetail(id: string): Promise<DedicatedActivityDetail | null> {
    const result = await firstValueFrom(this.http.get<ApiResponse<DedicatedActivityDetail | null>>(
      `${DEDICATED}/occurrences/${id}`));
    return result.data ?? null;
  }

  /** Abre el alta con los valores iniciales del origen dedicado. */
  protected openCreateForm(): void {
    if (this.source() !== 'dedicated') return;
    const category = this.createCategories()[0]?.value;
    if (!category) return;
    this.activityForm.enable({ emitEvent: false });
    this.editTarget.set('');
    this.rowVersions.set({ activity: '', occurrence: '' });
    this.formTeaching.set(category === 'DOCENCIA');
    this.formError.set('');
    this.repeatError.set('');
    this.saving.set(false);
    this.formMode.set('create');
    this.courseSelection.reset(null);
    this.professorSelection.reset([]);
    this.prepareScheduleFields(null, null);
    this.catalogError.set('');
    this.resetCreateRooms();
    this.activityForm.reset({
      category, type: '', title: '', description: '', published: true,
      date: this.form.controls.date.value, start: '08:00', end: '09:00', period: '', course: '', section: '',
      repeatUntil: '',
    }, { emitEvent: false });
  }

  private allowedAction(category: string, action: 'CREATE' | 'EDIT' | 'DELETE', suffix = ''): boolean {
    if (!hasVerifiedClassification(category)) return false;
    return !this.pilot() || this.auth.hasPermission?.(
      `ACTIVITY_${action}_${category === 'DOCENCIA' ? 'TEACHING' : 'NON_TEACHING'}_ACTIVITY${suffix}`) === true;
  }

  protected async searchAcademic(catalog: 'courses' | 'professors', search: string): Promise<void> {
    const revision = ++this.academicRequest[catalog];
    try {
      const response = await firstValueFrom(this.http.get<ApiResponse<AcademicOption[]>>(
        `${DEDICATED}/academic-options/${catalog}`, { params: { search } }));
      if (this.formMode() !== 'create' || revision !== this.academicRequest[catalog]) return;
      this.catalogError.set('');
      if (catalog === 'courses') this.courses.set(response.data);
      else {
        const selected = this.professors().filter(item => this.professorSelection.value.includes(item.id));
        this.professors.set([...new Map([...selected, ...response.data].map(item => [item.id, item])).values()]);
      }
    } catch {
      if (this.formMode() === 'create' && revision === this.academicRequest[catalog])
        this.catalogError.set('No fue posible consultar el catálogo académico.');
    }
  }

  protected selectCourse(option: AcademicOption | undefined): void {
    this.activityForm.patchValue({ period: option?.period ?? '', course: option?.course ?? '', section: option?.section ?? '' },
      { emitEvent: false });
  }

  private prepareScheduleFields(module: string | null, loan: string | null): void {
    this.scheduleRequest++;
    this.originalModule = module;
    this.originalLoanUser = loan;
    this.moduleSelection.reset(module);
    this.loanSelection.reset(loan);
    const { start, end } = this.activityForm.getRawValue();
    this.modules.set(module ? [{ code: module, start, end, label: module }] : []);
    this.loanUsers.set(loan ? [{ username: loan, name: loan }] : []);
    this.catalogError.set('');
  }

  protected async loadScheduleOptions(search = ''): Promise<void> {
    const revision = ++this.scheduleRequest;
    const date = this.activityForm.controls.date.value;
    if (!date) { this.catalogError.set('Completa la fecha para consultar los módulos.'); return; }
    try {
      const result = await firstValueFrom(this.http.get<ApiResponse<{ modules: ModuleOption[]; loanUsers: LoanUserOption[] }>>(
        `${DEDICATED}/academic-options/schedule`, { params: { date, search } }));
      if (revision !== this.scheduleRequest || this.formMode() === 'closed' || date !== this.activityForm.controls.date.value) return;
      const currentModule = this.modules().find(item => item.code === this.moduleSelection.value);
      const currentLoan = this.loanUsers().find(item => item.username === this.loanSelection.value);
      const modules = result.data.modules.map(item => ({ ...item, label: `${item.code} · ${item.start}–${item.end}` }));
      this.modules.set(currentModule && !modules.some(item => item.code === currentModule.code) ? [currentModule, ...modules] : modules);
      const loans = result.data.loanUsers;
      this.loanUsers.set(currentLoan && !loans.some(item => item.username === currentLoan.username) ? [currentLoan, ...loans] : loans);
      this.catalogError.set('');
    } catch {
      if (revision === this.scheduleRequest) this.catalogError.set('No fue posible consultar los módulos o usuarios de préstamo.');
    }
  }

  protected selectModule(module: ModuleOption | undefined): void {
    if (!module) return;
    this.activityForm.patchValue({ start: module.start, end: module.end }, { emitEvent: false });
    this.resetCreateRooms();
  }

  protected async loadCreateRooms(): Promise<void> {
    const { date, start, end } = this.activityForm.getRawValue();
    const revision = ++this.roomRequest;
    if (!date || !start || !end || end <= start) {
      this.catalogError.set('Completa la fecha y el horario para consultar salas.');
      return;
    }
    try {
      const response = await firstValueFrom(this.http.get<ApiResponse<CreateRoomOption[]>>(
        `${DEDICATED}/rooms/availability`, { params: { from: `${date}T${start}`, to: `${date}T${end}` } }));
      if (this.formMode() !== 'create' || revision !== this.roomRequest) return;
      this.catalogError.set('');
      this.createRooms.set(response.data.filter(room => room.active && room.available && room.canAssign)
        .map(room => ({ id: room.id, label: `${room.name} · ${room.sector}${room.isHybrid ? ' · Híbrida' : ''}` })));
    } catch {
      if (this.formMode() === 'create' && revision === this.roomRequest)
        this.catalogError.set('No fue posible consultar las salas del horario.');
    }
  }

  private resetCreateRooms(): void {
    this.roomRequest++;
    this.roomSelection.reset([]);
    this.createRooms.set([]);
  }

  /**
   * Abre la edición con los valores y las versiones de fila que publica el detalle dedicado.
   * La categoría persistida elige la ruta; sin clasificación no hay edición posible.
   */
  protected async openEditForm(id: string): Promise<void> {
    const version = ++this.detailVersion;
    let detail: DedicatedActivityDetail | null;
    try {
      detail = await this.fetchDedicatedDetail(id);
    } catch {
      if (version === this.detailVersion) this.error.set('No fue posible cargar el detalle de la actividad.');
      return;
    }
    if (version !== this.detailVersion || detail === null) return;

    const row = detail.activity;
    if (!hasVerifiedClassification(row.category)) {
      // La fila no está clasificada: no es una falta de permisos del operador.
      this.error.set('La actividad no tiene una clasificación verificada, por lo que no puede editarse.');
      return;
    }
    this.detail.set(dedicatedPanel(detail));
    this.editTarget.set(id);
    this.rowVersions.set({
      activity: detail.activityRowVersion ?? '', occurrence: detail.occurrenceRowVersion ?? '',
    });
    this.formTeaching.set(row.category === 'DOCENCIA');
    this.formError.set('');
    this.saving.set(false);
    this.formMode.set('edit');
    this.activityForm.patchValue({
      category: row.category, type: row.type, title: row.title, description: detail.description ?? '',
      published: row.published, date: isoDate(row.date), start: row.start ?? '', end: row.end ?? '',
      period: detail.period ?? '', course: row.course ?? '', section: row.section ?? '',
      // La edición alcanza una sola ocurrencia: nunca lleva límite de serie.
      repeatUntil: '',
    }, { emitEvent: false });
    this.prepareScheduleFields(row.module ?? null, detail.loanUsername ?? null);
    // El tipo es inmutable y la categoría la fija la ruta: ninguno se edita.
    this.activityForm.controls.type.disable({ emitEvent: false });
    this.activityForm.controls.category.disable({ emitEvent: false });
  }

  /** Cierra el formulario y descarta cualquier lista o detalle en curso. */
  protected closeForm(): void {
    this.invalidateRequests();
    this.formMode.set('closed');
    this.editTarget.set('');
    this.rowVersions.set({ activity: '', occurrence: '' });
    this.formError.set('');
    this.repeatError.set('');
    this.saving.set(false);
  }

  protected async save(): Promise<void> {
    const mode = this.formMode();
    if (this.saving() || mode === 'closed') return;
    const raw = this.activityForm.getRawValue() as ActivityFormValue;
    const teaching = this.formTeaching();
    if (!raw.type.trim() || !raw.title.trim() || !raw.date || !raw.start || !raw.end) {
      this.formError.set('Completá tipo, título, fecha y horario de la actividad.');
      return;
    }
    if (raw.end <= raw.start) {
      this.formError.set('La hora de fin debe ser posterior a la hora de inicio.');
      return;
    }
    if (teaching && (!raw.period.trim() || !raw.course.trim() || !raw.section.trim())) {
      this.formError.set('Una actividad docente requiere período, curso y sección.');
      return;
    }
    // La serie se valida antes de enviar: el límite se rechaza junto al campo, sin
    // descartar los valores ya ingresados.
    const limit = mode === 'create' ? raw.repeatUntil.trim() : '';
    this.repeatError.set('');
    if (limit) {
      const occurrences = weeklyOccurrences(raw.date, limit);
      if (occurrences === null) {
        this.repeatError.set('Ingresá una fecha límite válida para repetir la actividad.');
        return;
      }
      if (occurrences === 0) {
        this.repeatError.set('La fecha límite no puede ser anterior a la fecha de la actividad.');
        return;
      }
      if (occurrences > MAX_WEEKLY_OCCURRENCES) {
        this.repeatError.set('La serie no puede superar las 52 ocurrencias.');
        return;
      }
    }

    const segment = teaching ? 'teaching' : 'non-teaching';
    this.formError.set('');
    this.saving.set(true);
    try {
      if (mode === 'create') {
        const response = await firstValueFrom(this.http.post<ApiResponse<CreateActivityResult>>(
          `${DEDICATED}/${segment}`, this.createBody(raw, teaching, limit)));
        // Los identificadores de la serie solo confirman el alta: las fechas a refrescar
        // provienen del formulario, nunca de esa lista.
        const created = response.data?.occurrenceIds?.[0] ?? response.data?.activity?.activity?.id;
        await this.saved(raw.date, created === undefined || created === null ? '' : String(created), limit);
        return;
      }
      if (!this.editTarget()) {
        this.saving.set(false);
        this.formError.set('Volvé a abrir la actividad para editarla.');
        return;
      }
      const target = this.editTarget();
      await firstValueFrom(this.http.put<ApiResponse<DedicatedActivityDetail>>(
        `${DEDICATED}/${segment}/occurrences/${target}`, this.updateBody(raw, teaching)));
      await this.saved(raw.date, target);
    } catch (error) {
      this.saving.set(false);
      this.formError.set(this.saveMessage(error, mode));
    }
  }

  /** Cierra el formulario, refresca los días afectados y relee el detalle del mismo modo. */
  private async saved(date: string, id: string, limit = ''): Promise<void> {
    this.saving.set(false);
    this.closeForm();
    await this.refreshDays(date, limit);
    if (id) await this.loadDedicatedDetail(id);
  }

  /**
   * Refresca la vista visible y las fechas conocidas del formulario —inicio y límite de la
   * serie—: cambiar la fecha deja obsoleto el día visible. Las fechas se agrupan por valor
   * para consultar cada una una sola vez, nunca una por ocurrencia, y una respuesta tardía no
   * pisa un estado más reciente.
   */
  private async refreshDays(...anchors: string[]): Promise<void> {
    if (this.source() !== 'dedicated') return;
    const visible = this.days().map(item => item.date);
    if (!visible.length) return;
    const known = anchors.filter(anchor => civilDate(anchor) !== null);
    const targets = [...new Set([...visible, ...known])];
    const version = this.listVersion;
    const { category, sector, location } = this.form.getRawValue();
    try {
      const results = await firstValueFrom(forkJoin(targets.map(date =>
        this.http.get<ApiResponse<ActivityRow[]>>(DEDICATED, {
          params: { date, category, sector, location },
        }).pipe(map(rows => ({ date, rows: rows.data }))))));
      // Un refresco que llega tarde no reemplaza filas de una consulta más reciente.
      if (version !== this.listVersion) return;
      this.days.update(days => days.map(item => results.find(next => next.date === item.date) ?? item));
    } catch {
      if (version !== this.listVersion) return;
      this.error.set('No fue posible cargar las actividades.');
    }
  }

  /**
   * Abre la confirmación del cambio de suspensión de una ocurrencia. La acción solo aplica al
   * origen dedicado, con escrituras habilitadas y con una clasificación persistida verificada.
   * La confirmación se respalda con el detalle de la ocurrencia: su categoría elige la ruta y
   * sus versiones son las que el cambio exige devolver.
   */
  protected async openSuspensionPrompt(id: string | number): Promise<void> {
    if (this.source() !== 'dedicated' || this.writeCapability() !== 'available') return;
    const version = ++this.detailVersion;
    let detail: DedicatedActivityDetail | null;
    try {
      detail = await this.fetchDedicatedDetail(String(id));
    } catch {
      if (version === this.detailVersion) this.error.set('No fue posible cargar el detalle de la actividad.');
      return;
    }
    // Una lectura que llega tarde no abre la confirmación sobre un estado ya descartado.
    if (version !== this.detailVersion || detail === null) return;

    const row = detail.activity;
    if (!hasVerifiedClassification(row.category)) {
      // La fila no está clasificada: no es una falta de permisos del operador.
      this.error.set(
        'La actividad no tiene una clasificación verificada, por lo que no puede cambiar su suspensión.');
      return;
    }
    this.error.set('');
    this.notice.set('');
    // Cada confirmación es la única abierta: abrir una descarta la otra y sus versiones.
    this.cancelDeletion();
    this.savingSuspension.set(false);
    this.suspensionVersions.set({
      activity: detail.activityRowVersion ?? '', occurrence: detail.occurrenceRowVersion ?? '',
    });
    this.suspensionPrompt.set({
      id: String(row.id), title: row.title, date: row.date, suspended: !row.suspended,
      category: row.category,
    });
  }

  /** Cierra la confirmación sin enviar nada: la selección no se reutiliza después del diálogo. */
  protected cancelSuspension(): void {
    this.closeSuspension();
    this.suspensionVersions.set({ activity: '', occurrence: '' });
  }

  /**
   * Confirma el cambio con las versiones de la ocurrencia leídas para la confirmación. El
   * cuerpo lleva solo la bandera pedida: la categoría ya eligió la ruta y nunca se envía.
   */
  protected async submitSuspension(): Promise<void> {
    const prompt = this.suspensionPrompt();
    if (!prompt || this.savingSuspension()) return;
    const versions = this.suspensionVersions();
    this.savingSuspension.set(true);
    this.error.set('');
    this.notice.set('');
    const segment = prompt.category === 'DOCENCIA' ? 'teaching' : 'non-teaching';
    try {
      const response = await firstValueFrom(this.http.post<ApiResponse<ChangeSuspensionResult>>(
        `${DEDICATED}/${segment}/occurrences/${prompt.id}/suspension`, {
          suspended: prompt.suspended, activityRowVersion: versions.activity,
          occurrenceRowVersion: versions.occurrence,
        }));
      this.closeSuspension();
      // Repetir el estado vigente no escribe ni audita: se informa en lugar de culpar al operador.
      if (response.data?.outcome === 'Unchanged') {
        this.notice.set('La actividad ya estaba en ese estado; no se registró ningún cambio.');
      }
      await this.refreshSuspended(prompt.id, prompt.date);
    } catch (error) {
      this.closeSuspension();
      // Una versión rechazada no se conserva: el cambio siguiente vuelve a leer el detalle.
      this.suspensionVersions.set({ activity: '', occurrence: '' });
      this.error.set(this.suspensionMessage(error));
    }
  }

  /** Cierra la confirmación pendiente y habilita de nuevo la acción. */
  private closeSuspension(): void {
    this.suspensionPrompt.set(null);
    this.savingSuspension.set(false);
  }

  /**
   * Después de un cambio confirmado se refresca la fecha afectada —una consulta por fecha,
   * sin repetir ninguna— y se relee el detalle para conservar las versiones nuevas, de modo que
   * el cambio siguiente, reactivar o volver a suspender, no dependa de una lectura anterior.
   */
  private async refreshSuspended(id: string, date: string | null): Promise<void> {
    await this.refreshDays(isoDate(date));
    try {
      const detail = await this.fetchDedicatedDetail(id);
      if (!detail) return;
      this.suspensionVersions.set({
        activity: detail.activityRowVersion ?? '', occurrence: detail.occurrenceRowVersion ?? '',
      });
    } catch {
      // La lista ya se refrescó: un detalle que no llega no revierte el cambio confirmado.
    }
  }

  /**
   * Abre la confirmación de la baja de una ocurrencia. La acción solo aplica al origen dedicado,
   * con escrituras habilitadas y con una clasificación persistida verificada. La confirmación se
   * respalda con el detalle de la ocurrencia: su categoría elige el segmento de la ruta y sus
   * versiones quedan capturadas aquí, de modo que confirmar nunca rearma una selección vieja.
   */
  protected async openDeletionPrompt(id: string | number): Promise<void> {
    if (this.source() !== 'dedicated' || this.writeCapability() !== 'available') return;
    const version = ++this.detailVersion;
    let detail: DedicatedActivityDetail | null;
    try {
      detail = await this.fetchDedicatedDetail(String(id));
    } catch {
      if (version === this.detailVersion) this.error.set('No fue posible cargar el detalle de la actividad.');
      return;
    }
    // Una lectura que llega tarde no abre la confirmación sobre un estado ya descartado.
    if (version !== this.detailVersion || detail === null) return;

    const row = detail.activity;
    if (!hasVerifiedClassification(row.category)) {
      // La fila no está clasificada: no es una falta de permisos del operador.
      this.error.set(
        'La actividad no tiene una clasificación verificada, por lo que no puede eliminarse.');
      return;
    }
    this.error.set('');
    this.notice.set('');
    // Cada confirmación es la única abierta: abrir una descarta la otra y sus versiones.
    this.cancelSuspension();
    this.savingDeletion.set(false);
    this.deletionVersions.set({
      activity: detail.activityRowVersion ?? '', occurrence: detail.occurrenceRowVersion ?? '',
    });
    this.deletionPrompt.set({
      id: String(row.id), title: row.title, date: row.date, start: row.start, end: row.end,
      category: row.category,
    });
  }

  /** Cierra la confirmación de baja sin enviar nada: la selección no se reutiliza después. */
  protected cancelDeletion(): void {
    this.closeDeletion();
    this.deletionVersions.set({ activity: '', occurrence: '' });
  }

  /**
   * Confirma la baja con la identidad y las versiones capturadas al abrir el diálogo. El método
   * DELETE no lleva cuerpo: las dos versiones viajan escapadas en la consulta, y la categoría
   * persistida ya eligió el segmento de la ruta.
   */
  protected async submitDeletion(): Promise<void> {
    const prompt = this.deletionPrompt();
    if (!prompt || this.savingDeletion()) return;
    const versions = this.deletionVersions();
    this.savingDeletion.set(true);
    this.error.set('');
    this.notice.set('');
    try {
      await firstValueFrom(this.http.delete<ApiResponse<unknown>>(
        this.deletionUrl(prompt, versions)));
      this.cancelDeletion();
      // El detalle de la ocurrencia dada de baja deja de leerse: se retira del panel abierto.
      if (this.detail()?.id === prompt.id) this.detail.set(null);
      await this.refreshDeletionDate(prompt.date);
    } catch (error) {
      // Ninguna versión rechazada se conserva: el intento siguiente vuelve a leer el detalle.
      this.cancelDeletion();
      this.error.set(this.deletionMessage(error));
    }
  }

  /** Cierra la confirmación de baja pendiente y habilita de nuevo la acción. */
  private closeDeletion(): void {
    this.deletionPrompt.set(null);
    this.savingDeletion.set(false);
  }

  /**
   * Ruta de la baja: la categoría persistida fija el segmento y las dos versiones se escapan con
   * `encodeURIComponent`, que también protege el `+` y el `/` propios del base64.
   */
  private deletionUrl(prompt: DeletionPrompt, versions: RowVersions): string {
    const segment = prompt.category === 'DOCENCIA' ? 'teaching' : 'non-teaching';
    const query = `activityRowVersion=${encodeURIComponent(versions.activity)}`
      + `&occurrenceRowVersion=${encodeURIComponent(versions.occurrence)}`;
    return `${DEDICATED}/${segment}/occurrences/${encodeURIComponent(prompt.id)}?${query}`;
  }

  /**
   * Después de una baja confirmada se refresca una sola vez la fecha de la ocurrencia y se
   * reemplazan sus filas con la lectura del servidor: la lista nunca se muta de forma optimista,
   * de modo que una respuesta tardía no puede revivir la fila dada de baja.
   */
  private async refreshDeletionDate(date: string | null): Promise<void> {
    if (this.source() !== 'dedicated') return;
    const anchor = isoDate(date);
    // Una fecha que la pantalla no muestra no tiene filas que retirar.
    if (civilDate(anchor) === null || !this.days().some(item => item.date === anchor)) return;
    const version = this.listVersion;
    const { category, sector, location } = this.form.getRawValue();
    try {
      const result = await firstValueFrom(this.http.get<ApiResponse<ActivityRow[]>>(DEDICATED, {
        params: { date: anchor, category, sector, location },
      }));
      // Un refresco que llega tarde no reemplaza filas de una consulta más reciente.
      if (version !== this.listVersion) return;
      this.days.update(days => days.map(item => item.date === anchor
        ? { date: anchor, rows: result.data } : item));
    } catch {
      if (version !== this.listVersion) return;
      this.error.set('No fue posible cargar las actividades.');
    }
  }

  /** Mensaje sanitizado de la baja: nunca repite detalles internos del servidor. */
  private deletionMessage(error: unknown): string {
    const status = error instanceof HttpErrorResponse ? error.status : 0;
    switch (status) {
      case 400: return 'La solicitud de baja no es válida. Volvé a cargar la actividad e intentá nuevamente.';
      case 403: return 'No tienes permiso para eliminar actividades de esta categoría.';
      case 404: return 'La actividad ya no existe o fue eliminada.';
      case 409: return 'La actividad cambió desde que la abriste. Volvé a cargarla antes de eliminarla.';
      default: return 'No fue posible eliminar la actividad. Intentá nuevamente más tarde.';
    }
  }

  /**
   * Cuerpo del alta: la categoría la fija la ruta y nunca se envía. El límite solo viaja
   * cuando el operador lo completó; sin él el cuerpo es idéntico al alta individual.
   */
  private createBody(raw: ActivityFormValue, teaching: boolean, limit = ''): Record<string, unknown> {
    const body: Record<string, unknown> = {
      type: raw.type.trim(), title: raw.title.trim(), description: nullable(raw.description),
      date: raw.date, start: raw.start, end: raw.end, published: raw.published,
      period: teaching ? nullable(raw.period) : null,
      courseCode: teaching ? nullable(raw.course) : null,
      sectionCode: teaching ? nullable(raw.section) : null,
    };
    if (limit) body['repeatUntil'] = limit;
    if (this.roomSelection.value.length) body['roomIds'] = this.roomSelection.value;
    if (teaching && this.professorSelection.value.length) body['professorIds'] = this.professorSelection.value;
    if (this.moduleSelection.value) body['moduleCode'] = this.moduleSelection.value;
    if (this.loanSelection.value) body['loanUsername'] = this.loanSelection.value;
    return body;
  }

  /** Cuerpo de la edición: ni la categoría ni el tipo viajan; las versiones son las del detalle. */
  private updateBody(raw: ActivityFormValue, teaching: boolean): Record<string, unknown> {
    const versions = this.rowVersions();
    return {
      title: raw.title.trim(), description: nullable(raw.description), published: raw.published,
      date: raw.date, start: raw.start, end: raw.end,
      period: teaching ? nullable(raw.period) : null,
      courseCode: teaching ? nullable(raw.course) : null,
      sectionCode: teaching ? nullable(raw.section) : null,
      activityRowVersion: versions.activity, occurrenceRowVersion: versions.occurrence,
      ...(this.moduleSelection.value !== this.originalModule ? { moduleCode: this.moduleSelection.value ?? '' } : {}),
      ...(this.loanSelection.value !== this.originalLoanUser ? { loanUsername: this.loanSelection.value ?? '' } : {}),
    };
  }

  /** Mensaje sanitizado del cambio de suspensión: nunca repite detalles internos del servidor. */
  private suspensionMessage(error: unknown): string {
    const status = error instanceof HttpErrorResponse ? error.status : 0;
    switch (status) {
      case 400: return 'La solicitud de suspensión no es válida. Volvé a cargar la actividad e intentá nuevamente.';
      case 403: return 'No tienes permiso para cambiar la suspensión de actividades de esta categoría.';
      case 404: return 'La actividad ya no existe o fue eliminada.';
      case 409: return 'La actividad cambió desde que la abriste. Volvé a cargarla antes de cambiar la suspensión.';
      default: return 'No fue posible cambiar la suspensión de la actividad. Intentá nuevamente más tarde.';
    }
  }

  /** Mensaje sanitizado del guardado: nunca repite detalles internos del servidor. */
  private saveMessage(error: unknown, mode: FormMode): string {
    const status = error instanceof HttpErrorResponse ? error.status : 0;
    switch (status) {
      case 400: return 'La actividad enviada no es válida. Revisá los datos e intentá nuevamente.';
      case 403: return mode === 'create'
        ? 'No tienes permiso para registrar actividades de esta categoría.'
        : 'No tienes permiso para editar actividades de esta categoría.';
      case 404: return 'La actividad ya no existe o fue eliminada.';
      case 409: return 'La actividad cambió desde que la abriste. Volvé a cargarla antes de editarla.';
      default: return 'No fue posible guardar la actividad. Intentá nuevamente más tarde.';
    }
  }
}
