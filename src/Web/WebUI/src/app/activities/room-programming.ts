import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, input, OnInit, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

interface RoomBlock { title: string; from: string; to: string; suspended: boolean; }
interface ProgramModule { code: string; start: string; end: string; }
interface RoomProgram {
  code: string;
  name: string;
  sector: string;
  isHybrid: boolean;
  blocks: RoomBlock[];
}

interface ProgramDay { modules: ProgramModule[]; rooms: RoomProgram[]; }

@Component({
  selector: 'app-room-programming',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="card card-body mb-3" aria-labelledby="room-programming-title">
      <h2 id="room-programming-title" class="h5">Programación de salas · {{ date() }}</h2>
      @if (loading()) { <p role="status">Cargando programación…</p> }
      @if (failed()) { <p role="alert">No fue posible consultar la programación de salas.</p> }
      @if (rows(); as rooms) {
        <div class="table-responsive">
          <table class="table table-sm">
            <thead><tr>
              <th scope="col">Sala</th><th scope="col">Sector</th>
              @for (module of modules(); track module.code) {
                <th scope="col">{{ module.code }} <small>{{ module.start }}–{{ module.end }}</small></th>
              }
              <th scope="col">{{ modules().length ? 'Fuera de módulo' : 'Ocupación' }}</th>
            </tr></thead>
            <tbody>
              @for (room of rooms; track room.code) {
                <tr>
                  <th scope="row">{{ room.name }} @if (room.isHybrid) { · Híbrida }</th><td>{{ room.sector }}</td>
                  @for (module of modules(); track module.code) {
                    <td>
                      @for (block of inModule(room, module); track $index) {
                        <div>{{ block.title }} @if (block.suspended) { · Suspendida }</div>
                      } @empty { — }
                    </td>
                  }
                  <td>
                    @for (block of outsideModules(room); track $index) {
                      <div>{{ block.from.slice(11, 16) }}–{{ block.to.slice(11, 16) }} · {{ block.title }}
                        @if (block.suspended) { · Suspendida }
                      </div>
                    } @empty { — }
                  </td>
                </tr>
              } @empty { <tr><td [attr.colspan]="modules().length + 3">No hay salas en este sector.</td></tr> }
            </tbody>
          </table>
        </div>
      }
      <div class="d-flex justify-content-end gap-2 d-print-none">
        <button type="button" class="btn btn-clear" (click)="closed.emit()">Cerrar</button>
        @if (rows()) {
          <button type="button" class="btn btn-outline-primary" (click)="print()">Imprimir o guardar PDF</button>
        }
      </div>
    </section>
  `,
})
export class RoomProgramming implements OnInit {
  readonly date = input.required<string>();
  readonly sector = input.required<string>();
  readonly closed = output<void>();
  protected readonly rows = signal<RoomProgram[] | null>(null);
  protected readonly modules = signal<ProgramModule[]>([]);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);

  ngOnInit(): void {
    this.http.get<{ data: ProgramDay }>('/api/activities/dedicated/rooms/programming',
      { params: { date: this.date(), sector: this.sector() } }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ({ data }) => {
        this.rows.set(data.rooms);
        this.modules.set(data.modules);
        this.loading.set(false);
      },
      error: () => {
        this.failed.set(true);
        this.loading.set(false);
      },
    });
  }

  protected print(): void { window.print(); }

  protected inModule(room: RoomProgram, module: ProgramModule): RoomBlock[] {
    return room.blocks.filter(block => this.overlaps(block, module));
  }

  protected outsideModules(room: RoomProgram): RoomBlock[] {
    return room.blocks.filter(block => !this.modules().some(module => this.overlaps(block, module)));
  }

  private overlaps(block: RoomBlock, module: ProgramModule): boolean {
    return block.from < `${this.date()}T${module.end}:00` && block.to > `${this.date()}T${module.start}:00`;
  }
}
