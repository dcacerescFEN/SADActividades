import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../core/auth/auth-service';
import { expectNoLegacy, isWriteProbe, open, probe, settle } from './activities-test-helpers';

describe('ActivitiesHome en el piloto', () => {
  let controller: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [
      provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: {
        activitiesPilot: () => ({ writes: true }),
        hasPermission: (permission: string) => permission === 'ACTIVITY_CREATE_NON_TEACHING_ACTIVITY',
      } },
    ] });
    controller = TestBed.inject(HttpTestingController);
  });

  afterEach(() => controller.verify());

  it('mantiene el origen dedicado cuando el catálogo del piloto devuelve 404', async () => {
    const fixture = open();
    probe(controller, fixture, 404);
    await settle(fixture);
    expect(fixture.nativeElement.textContent).toContain('No fue posible determinar el origen');
    expectNoLegacy(controller);
  });

  it('ofrece el alta no docente sin sondear la escritura docente', async () => {
    const fixture = open();
    probe(controller, fixture);
    await settle(fixture);
    controller.expectNone(isWriteProbe);
    const button = fixture.nativeElement.querySelector('[data-action="create"]') as HTMLButtonElement;
    expect(button).not.toBeNull();
    button.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.activityForm.controls.category.value).toBe('OTRO');
  });
});
