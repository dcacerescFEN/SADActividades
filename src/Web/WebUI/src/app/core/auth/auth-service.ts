import { Injectable, InjectionToken, inject, signal } from '@angular/core';
import Keycloak from 'keycloak-js';
import { hasClientAccess, hasClientPermission } from './site-access';

export const AUTH_STATUS = {
  INITIALIZING: 'initializing',
  READY: 'ready',
  UNAVAILABLE: 'unavailable',
} as const;

export type AuthStatus = (typeof AUTH_STATUS)[keyof typeof AUTH_STATUS];

export interface PublicKeycloakConfig {
  url: string;
  realm: string;
  clientId: string;
  activitiesPilot?: { writes: boolean };
}

export const KEYCLOAK_FACTORY = new InjectionToken<(config: PublicKeycloakConfig) => Keycloak>(
  'KEYCLOAK_FACTORY', { providedIn: 'root', factory: () => (config) => new Keycloak(config) },
);

/** Formato del nombre corto de un permiso del módulo; los nombres legados no encajan. */
const ACTIVITY_PERMISSION_PATTERN = /^ACTIVITY_[A-Z0-9_]+$/;

function isConfiguration(value: unknown): value is PublicKeycloakConfig {
  if (typeof value !== 'object' || value === null) return false;
  const url = Reflect.get(value, 'url');
  const realm = Reflect.get(value, 'realm');
  const clientId = Reflect.get(value, 'clientId');
  if (typeof url !== 'string' || typeof realm !== 'string' || typeof clientId !== 'string'
    || !realm.trim() || !clientId.trim()) return false;
  try {
    return new URL(url).protocol === 'https:';
  } catch {
    return false;
  }
}

async function within<T>(
  promise: Promise<T>, milliseconds: number, cancel?: () => void,
): Promise<T> {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const timeout = new Promise<never>((_, reject) => {
    timer = setTimeout(() => {
      cancel?.();
      reject(new Error('timeout'));
    }, milliseconds);
  });
  try {
    return await Promise.race([promise, timeout]);
  } finally {
    if (timer !== undefined) clearTimeout(timer);
  }
}

async function loadPublicConfiguration(): Promise<{ response: Response; configuration: unknown }> {
  const controller = new AbortController();
  const operation = (async () => {
    const response = await fetch('/api/config/keycloak', { signal: controller.signal });
    const configuration: unknown = await response.json();
    return { response, configuration };
  })();
  return within(operation, 10_000, () => controller.abort());
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly createKeycloak = inject(KEYCLOAK_FACTORY);
  private keycloak?: Keycloak;
  private readonly authStatus = signal<AuthStatus>(AUTH_STATUS.INITIALIZING);
  private readonly authError = signal('');
  private readonly authenticated = signal(false);
  private readonly user = signal('');
  private readonly displayName = signal('');
  private readonly access = signal<unknown>(undefined);
  private readonly pilot = signal<{ writes: boolean } | null>(null);
  private clientId = '';

  readonly status = this.authStatus.asReadonly();
  readonly error = this.authError.asReadonly();
  readonly isAuthenticated = this.authenticated.asReadonly();
  readonly username = this.user.asReadonly();
  readonly name = this.displayName.asReadonly();
  /** Claim `resource_access` del token; `undefined` cuando no hay sesión iniciada. */
  readonly resourceAccess = this.access.asReadonly();
  readonly activitiesPilot = this.pilot.asReadonly();

  async initialize(): Promise<void> {
    this.authStatus.set(AUTH_STATUS.INITIALIZING);
    this.authError.set('');
    this.pilot.set(null);
    try {
      const { response, configuration } = await loadPublicConfiguration();
      if (!response.ok || !isConfiguration(configuration)) {
        this.setUnavailable('La autenticación no está disponible.');
        return;
      }

      const keycloak = this.createKeycloak(configuration);
      const pilot = configuration.activitiesPilot;
      if (pilot && typeof pilot.writes === 'boolean') this.pilot.set({ writes: pilot.writes });
      this.clientId = configuration.clientId;
      this.keycloak = keycloak;
      keycloak.onAuthLogout = () => this.syncSession();
      keycloak.onTokenExpired = () => { void this.getValidToken().catch(() => undefined); };
      await within(keycloak.init({
        onLoad: 'check-sso', pkceMethod: 'S256', responseMode: 'query', checkLoginIframe: false,
      }), 10_000);
      this.syncSession();
      this.authStatus.set(AUTH_STATUS.READY);
    } catch {
      this.setUnavailable('No fue posible iniciar la autenticación.');
    }
  }

  async login(returnUrl = '/'): Promise<void> {
    if (this.status() !== AUTH_STATUS.READY) return;
    const redirect = new URL(returnUrl, window.location.origin);
    if (redirect.origin !== window.location.origin)
      throw new Error('El destino de acceso debe pertenecer a esta aplicación.');
    await this.requireKeycloak().login({ redirectUri: redirect.href });
  }

  async logout(): Promise<void> {
    await this.requireKeycloak().logout({ redirectUri: window.location.origin + '/' });
    this.clearSession();
  }

  async getValidToken(): Promise<string | undefined> {
    if (this.status() !== AUTH_STATUS.READY) return undefined;
    const keycloak = this.requireKeycloak();
    if (!keycloak.authenticated) {
      this.syncSession();
      return undefined;
    }
    try {
      await keycloak.updateToken(30);
      this.syncSession();
      return keycloak.token;
    } catch {
      keycloak.clearToken();
      this.clearSession();
      throw new Error('La sesión ha expirado. Inicia sesión nuevamente.');
    }
  }

  /**
   * Verifica un permiso del módulo por su nombre corto contra los roles del cliente
   * configurado. Keycloak publica el rol como PERMISSION_ + nombre corto, igual que la
   * API: los roles administrativos del módulo satisfacen cualquier permiso, mientras que
   * los nombres legados, el identificador completo y los roles de otros clientes o de
   * realm nunca se aceptan.
   */
  hasPermission(permission: string): boolean {
    if (!this.authenticated()) return false;
    if (!ACTIVITY_PERMISSION_PATTERN.test(permission)) return false;
    return hasClientPermission(this.access(), this.clientId, permission);
  }

  /** Indica si el token concede acceso al sitio del cliente indicado. */
  hasSiteAccess(clientId: string): boolean {
    return this.authenticated() && hasClientAccess(this.access(), clientId);
  }

  private requireKeycloak(): Keycloak {
    if (!this.keycloak) throw new Error('Keycloak no está inicializado.');
    return this.keycloak;
  }

  private syncSession(): void {
    const authenticated = this.keycloak?.authenticated === true;
    this.authenticated.set(authenticated);
    const username: unknown = this.keycloak?.tokenParsed?.['preferred_username'];
    this.user.set(authenticated && typeof username === 'string' ? username : '');
    const name: unknown = this.keycloak?.tokenParsed?.['name'];
    this.displayName.set(authenticated && typeof name === 'string' ? name.trim() : '');
    this.access.set(authenticated ? this.keycloak?.tokenParsed?.['resource_access'] : undefined);
  }

  private clearSession(): void {
    this.authenticated.set(false);
    this.user.set('');
    this.displayName.set('');
    this.access.set(undefined);
  }

  private setUnavailable(message: string): void {
    this.clearSession();
    this.authStatus.set(AUTH_STATUS.UNAVAILABLE);
    this.authError.set(message);
  }
}
