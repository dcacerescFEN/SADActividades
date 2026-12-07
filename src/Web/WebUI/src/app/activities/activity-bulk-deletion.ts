import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, input, OnInit, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';

interface Candidate {
  activity: { id: string; title: string; start: string; end: string; course: string | null };
  activityRowVersion: string;
  occurrenceRowVersion: string;
}

@Component({
  selector: 'app-activity-bulk-deletion',
  imports: [ReactiveFormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="card card-body mb-3" aria-labelledby="bulk-deletion-title">
      <h2 class="h5" id="bulk-deletion-title">Baja múltiple</h2>
      <form [formGroup]="filters" (ngSubmit)="search()" class="d-flex flex-wrap align-items-end gap-2">
        <div class="form-floating">
          <input id="bulk-date" class="form-control" type="date" formControlName="date" placeholder="Fecha">
          <label for="bulk-date">Fecha</label>
        </div>
        <div class="form-floating">
          <input id="bulk-course" class="form-control" maxlength="30" formControlName="course" placeholder="Curso">
          <label for="bulk-course">Código de curso</label>
        </div>
        <div class="form-floating">
          <input id="bulk-from" class="form-control" type="time" formControlName="from" placeholder="Desde">
          <label for="bulk-from">Desde</label>
        </div>
        <div class="form-floating">
          <input id="bulk-to" class="form-control" type="time" formControlName="to" placeholder="Hasta">
          <label for="bulk-to">Hasta</label>
        </div>
        <button type="submit" class="btn btn-outline-primary" [disabled]="busy() || filters.invalid">Buscar</button>
      </form>
      @if (message()) { <p class="mt-2 mb-0" role="status">{{ message() }}</p> }
      @if (candidates(); as results) {
        <fieldset class="mt-2" [disabled]="busy() || confirming()">
          <legend class="h6">Actividades elegibles</legend>
          @for (candidate of results; track candidate.activity.id) {
            <label class="form-check d-block">
              <input class="form-check-input" type="checkbox" [checked]="selection().has(candidate.activity.id)"
                (change)="select(candidate.activity.id, $event)">
              {{ candidate.activity.title }} · {{ candidate.activity.start }}–{{ candidate.activity.end }}
              @if (candidate.activity.course) { · {{ candidate.activity.course }} }
            </label>
          } @empty { <p>No hay actividades que coincidan.</p> }
        </fieldset>
        @if (results.length === 100) { <p>Se muestran hasta 100 resultados. Usa los filtros para acotar la selección.</p> }
      }
      <div class="d-flex justify-content-end gap-2 mt-3">
        @if (confirming()) {
          <p class="align-self-center mb-0">Se darán de baja {{ selection().size }} actividades de la selección.</p>
          <button type="button" class="btn btn-clear" [disabled]="busy()" (click)="confirming.set(false)">Cancelar</button>
          <button type="button" class="btn btn-danger" [disabled]="busy()" (click)="remove()">Confirmar baja</button>
        } @else {
          <button type="button" class="btn btn-clear" [disabled]="busy()" (click)="closed.emit()">Cerrar</button>
          <button type="button" class="btn btn-danger" [disabled]="busy() || selection().size === 0"
            (click)="confirming.set(true)">Dar de baja selección</button>
        }
      </div>
    </section>
  `,
})
export class ActivityBulkDeletion implements OnInit {
  readonly date = input.required<string>();
  readonly closed = output<void>();
  readonly completed = output<number>();
  protected readonly filters = inject(FormBuilder).nonNullable.group({
    date: ['', Validators.required], course: '', from: '', to: '',
  });
  protected readonly candidates = signal<Candidate[] | null>(null);
  protected readonly selection = signal<ReadonlySet<string>>(new Set());
  protected readonly confirming = signal(false);
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly path = '/api/activities/dedicated/bulk-deletion';
  private revision = 0;

  ngOnInit(): void {
    this.filters.controls.date.setValue(this.date());
    this.filters.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.resetSelection());
  }

  protected search(): void {
    if (this.filters.invalid || this.busy()) return;
    this.resetSelection();
    const revision = this.revision;
    this.busy.set(true);
    const params = Object.fromEntries(Object.entries(this.filters.getRawValue()).filter(([, value]) => value));
    this.http.get<{ data: Candidate[] }>(this.path, { params }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ({ data }) => {
        if (revision === this.revision) this.candidates.set(data);
        this.busy.set(false);
      },
      error: () => {
        if (revision === this.revision) this.message.set('No fue posible obtener la selección de actividades.');
        this.busy.set(false);
      },
    });
  }

  protected select(id: string, event: Event): void {
    const values = new Set(this.selection());
    if ((event.target as HTMLInputElement).checked) values.add(id);
    else values.delete(id);
    this.selection.set(values);
  }

  protected remove(): void {
    if (!this.confirming() || this.busy() || this.selection().size === 0) return;
    const targets = this.candidates()?.filter(item => this.selection().has(item.activity.id))
      .map(item => ({ id: item.activity.id, activityRowVersion: item.activityRowVersion,
        occurrenceRowVersion: item.occurrenceRowVersion }));
    const { date, from, to, course } = this.filters.getRawValue();
    this.busy.set(true);
    this.filters.disable({ emitEvent: false });
    this.http.post<{ data: number }>(this.path, { date, from: from || null, to: to || null, course, targets })
      .pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: ({ data }) => {
          this.finish();
          this.message.set(`Se dieron de baja ${data} actividades.`);
          this.completed.emit(data);
        },
        error: (error: unknown) => {
          this.finish();
          this.message.set(error instanceof HttpErrorResponse && error.status === 409
            ? 'La selección cambió. Vuelve a consultar las actividades.'
            : 'No fue posible dar de baja la selección.');
        },
      });
  }

  private finish(): void {
    this.filters.enable({ emitEvent: false });
    this.busy.set(false);
    this.resetSelection();
  }

  private resetSelection(): void {
    this.revision++;
    this.candidates.set(null);
    this.selection.set(new Set());
    this.confirming.set(false);
    this.message.set('');
  }
}
