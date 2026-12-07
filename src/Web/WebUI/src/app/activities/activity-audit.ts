import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

interface AuditEntry {
  id: string;
  action: string;
  actor: string;
  recordedAt: string;
}

@Component({
  selector: 'app-activity-audit',
  imports: [DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="mt-3" aria-label="Auditoría de actividad">
      <button type="button" class="btn btn-clear" [disabled]="loading()" (click)="load()">Ver auditoría</button>
      @if (error()) { <p role="alert">{{ error() }}</p> }
      @if (entries(); as audit) {
        <ul class="list-group mt-2">
          @for (item of audit; track item.id) {
            <li class="list-group-item">
              {{ label(item.action) }} · {{ item.actor }} · {{ item.recordedAt | date:'dd/MM/yyyy HH:mm' }}
            </li>
          } @empty {
            <li class="list-group-item">No hay cambios registrados.</li>
          }
        </ul>
        @if (next()) {
          <button type="button" class="btn btn-clear mt-2" [disabled]="loading()" (click)="load(next())">Ver cambios anteriores</button>
        }
      }
    </section>
  `,
})
export class ActivityAudit {
  readonly occurrenceId = input.required<string>();
  protected readonly entries = signal<AuditEntry[] | null>(null);
  protected readonly next = signal('');
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);

  protected load(before = ''): void {
    this.loading.set(true);
    this.error.set('');
    const url = `/api/activities/dedicated/occurrences/${encodeURIComponent(this.occurrenceId())}/audit`;
    this.http.get<{ data: AuditEntry[] }>(url, { params: before ? { beforeId: before } : {} })
      .pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: ({ data }) => {
          this.entries.set(before ? [...(this.entries() ?? []), ...data] : data);
          this.next.set(data.length === 50 ? data[49].id : '');
          this.loading.set(false);
        },
        error: () => {
          this.loading.set(false);
          this.error.set('No fue posible consultar la auditoría de esta actividad.');
        },
      });
  }

  protected label(action: string): string {
    const labels: Record<string, string> = {
      alta: 'Alta', edicion: 'Edición', suspension: 'Suspensión', reactivacion: 'Reactivación',
      baja: 'Baja', asignacion_salas: 'Asignación de salas', clasificacion: 'Clasificación',
    };
    return labels[action] ?? action;
  }
}
