import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

interface RoomOption {
  id: string;
  name: string;
  sector: string;
  isHybrid: boolean;
  active: boolean;
  available: boolean;
  assigned: boolean;
  canAssign: boolean;
}

export interface RoomAssignmentTarget {
  id: string;
  date: string;
  start: string;
  end: string;
  occurrenceRowVersion: string;
}

@Component({
  selector: 'app-activity-room-assignment',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="mt-3" aria-label="Salas de la actividad">
      <button type="button" class="btn btn-clear" [disabled]="busy()" (click)="load()">Consultar salas</button>
      @if (message()) { <p class="mt-2 mb-0" role="status">{{ message() }}</p> }
      @if (rooms(); as options) {
        <fieldset class="mt-2" [disabled]="busy()">
          <legend class="h6">Salas para este horario</legend>
          @for (room of options; track room.id) {
            <label class="form-check d-block">
              <input type="checkbox" class="form-check-input" [checked]="selected().has(room.id)"
                [disabled]="!canWrite() || !room.canAssign || (!room.assigned && (!room.active || !room.available))"
                (change)="select(room.id, $event)">
              <span class="form-check-label">{{ room.name }} · {{ room.sector }}
                @if (room.isHybrid) { · Híbrida }
                @if (!room.active) { · Inactiva }
                @else if (!room.available) { · Ocupada }
              </span>
            </label>
          } @empty {
            <p>No hay salas en el catálogo.</p>
          }
          @if (changed()) {
            <div class="d-flex justify-content-end gap-2 mt-2">
              <button type="button" class="btn btn-clear" (click)="cancel()">Cancelar</button>
              <button type="button" class="btn btn-save" (click)="save()">Guardar</button>
            </div>
          }
        </fieldset>
      }
    </section>
  `,
})
export class ActivityRoomAssignment {
  readonly target = input.required<RoomAssignmentTarget>();
  readonly canWrite = input(false);
  readonly saved = output<void>();
  protected readonly rooms = signal<RoomOption[] | null>(null);
  protected readonly selected = signal<ReadonlySet<string>>(new Set());
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly changed = computed(() =>
    this.rooms()?.some(room => room.assigned !== this.selected().has(room.id)) ?? false);
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private loadedTarget: RoomAssignmentTarget | undefined;

  protected load(): void {
    const target = this.target();
    this.rooms.set(null);
    this.message.set('');
    this.busy.set(true);
    this.http.get<{ data: RoomOption[] }>('/api/activities/dedicated/rooms/availability', {
      params: { from: `${target.date}T${target.start}`, to: `${target.date}T${target.end}`, occurrenceId: target.id },
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: response => {
        this.loadedTarget = target;
        this.rooms.set(response.data);
        this.cancel();
        this.busy.set(false);
      },
      error: () => {
        this.message.set('No fue posible consultar la disponibilidad.');
        this.busy.set(false);
      },
    });
  }

  protected select(id: string, event: Event): void {
    const next = new Set(this.selected());
    if ((event.target as HTMLInputElement).checked) next.add(id);
    else next.delete(id);
    this.selected.set(next);
  }

  protected cancel(): void {
    this.selected.set(new Set(this.rooms()?.filter(room => room.assigned).map(room => room.id)));
  }

  protected save(): void {
    const current = this.target();
    if (!this.canWrite() || !this.changed() || this.busy()) return;
    if (this.loadedTarget?.occurrenceRowVersion !== current.occurrenceRowVersion || this.loadedTarget.id !== current.id) {
      this.rooms.set(null);
      this.message.set('La actividad cambió. Vuelve a consultar las salas.');
      return;
    }

    this.busy.set(true);
    this.http.put(`/api/activities/dedicated/occurrences/${encodeURIComponent(current.id)}/rooms`, {
      roomIds: [...this.selected()], occurrenceRowVersion: current.occurrenceRowVersion,
    }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.rooms.set(null);
        this.busy.set(false);
        this.message.set('Asignación de salas guardada.');
        this.saved.emit();
      },
      error: (error: unknown) => {
        this.rooms.set(null);
        this.busy.set(false);
        this.message.set(error instanceof HttpErrorResponse && error.status === 409
          ? 'La disponibilidad o la actividad cambió. Vuelve a abrir el detalle.'
          : 'No fue posible guardar la asignación de salas.');
      },
    });
  }
}
