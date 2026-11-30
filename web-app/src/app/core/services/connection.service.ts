import { Injectable, inject, signal } from '@angular/core';
import { Observable, BehaviorSubject, Subject, from, of, throwError } from 'rxjs';
import { catchError, map, switchMap, tap } from 'rxjs/operators';
import { ApiService } from './api.service';
import { apiPath } from './api-path';
import { ServiceBusConnection, ConnectionStatus, AzureAuthType, ImportPreview } from '../models';
import { ProviderType, ProviderInfo, ProviderCapabilities, toProviderType } from '../models/provider.model';


/**
 * Request payload for testing a connection.
 * Supports both Azure Service Bus (connectionString) and RabbitMQ (host-based) configurations.
 */
export interface TestConnectionRequest {
  /** Azure Service Bus connection string (for Azure provider) */
  connectionString?: string;

  /** Provider type to determine which connection method to use */
  providerType?: ProviderType;

  /** RabbitMQ host name */
  hostName?: string;

  /** RabbitMQ port (default: 5672) */
  port?: number;

  /** RabbitMQ username */
  userName?: string;

  /** RabbitMQ password */
  password?: string;

  /** RabbitMQ virtual host (default: "/") */
  virtualHost?: string;

  /** RabbitMQ management API port (default: 15672) */
  managementPort?: number;

  // Azure identity-based auth fields. Optional for backward compatibility.

  /** Azure authentication strategy. Defaults to 'ConnectionString' on the backend. */
  authType?: AzureAuthType;

  /** Fully qualified Service Bus namespace (e.g. "contoso.servicebus.windows.net"). */
  fullyQualifiedNamespace?: string;

  /** Azure AD tenant ID. */
  tenantId?: string;

  /** Service Principal client ID (required when authType is 'ServicePrincipal'). */
  servicePrincipalClientId?: string;

  /** Service Principal client secret (required when authType is 'ServicePrincipal'). */
  clientSecret?: string;
}

/** The API names the provider; the app compares it as the enum number. */
const withProviderType = (connection: ServiceBusConnection): ServiceBusConnection =>
  ({ ...connection, providerType: toProviderType(connection.providerType) });

/** One connection the API holds open. */
export interface OpenConnection {
  connectionId: string | null;
  target: string;
  providerType: string;
  active: boolean;
}

@Injectable({
  providedIn: 'root'
})
export class ConnectionService {
  private api = inject(ApiService);
  private connectionStatusSubject = new BehaviorSubject<ConnectionStatus>({ connected: false });
  connectionStatus$ = this.connectionStatusSubject.asObservable();

  /** The stored connection this app connected; null when none, or when the status came from the API alone. */
  currentConnectionId: string | null = null;

  private beforeSwitch: () => Promise<void> = () => Promise.resolve();
  private beforeClose: (connectionId: string | null) => Promise<void> = () => Promise.resolve();

  /** The connections the API holds open, as last read; more than one can be open at the same time. */
  readonly open = signal<OpenConnection[]>([]);

  constructor() {
    this.refreshStatus();
    this.refreshOpen();
  }

  /** Whether a stored connection is open now, as last read. */
  isOpen(connectionId: string): boolean {
    return this.open().some(o => o.connectionId === connectionId);
  }

  /** Reads which connections are open again; a read that fails keeps the list it had. */
  refreshOpen(): void {
    this.getOpenConnections().subscribe({ next: open => this.open.set(open), error: () => undefined });
  }

  /** What the broker of one open connection can do, as that connection reports it. */
  getOpenCapabilities(connectionId: string): Observable<ProviderCapabilities> {
    return this.api.get<ProviderCapabilities>(apiPath`connections/${connectionId}/capabilities`);
  }

  /** The connections the API holds open, each with its broker; more than one once several can be open. */
  getOpenConnections(): Observable<OpenConnection[]> {
    return this.api.get<{ connections: OpenConnection[] }>('connections/open').pipe(map(answer => answer.connections ?? []));
  }

  getConnections(): Observable<ServiceBusConnection[]> {
    return this.api.get<ServiceBusConnection[]>('connections').pipe(map(list => list.map(withProviderType)));
  }

  getConnection(id: string): Observable<ServiceBusConnection> {
    return this.api.get<ServiceBusConnection>(apiPath`connections/${id}`).pipe(map(withProviderType));
  }

  /** Emits after a stored connection is saved, so what shows its environment can read it again. */
  readonly saved$ = new Subject<void>();

  saveConnection(connection: Partial<ServiceBusConnection>): Observable<ServiceBusConnection> {
    return this.api.post<ServiceBusConnection>('connections', connection).pipe(tap(() => this.saved$.next()));
  }

  /**
   * Tests a connection with provider-specific configuration.
   * Supports both Azure Service Bus (connectionString) and RabbitMQ (host-based) configurations.
   *
   * @param request - The connection test request containing provider-specific configuration
   * @returns Observable with test result
   */
  testConnection(request: TestConnectionRequest): Observable<{ success: boolean }>;

  /**
   * Tests a connection using a connection string (Azure Service Bus).
   * @deprecated Use testConnection(TestConnectionRequest) for multi-provider support
   * @param connectionString - The Azure Service Bus connection string
   * @returns Observable with test result
   */
  testConnection(connectionString: string): Observable<{ success: boolean }>;

  /**
   * Tests a connection using either a request object or connection string.
   */
  testConnection(requestOrConnectionString: TestConnectionRequest | string): Observable<{ success: boolean }> {
    // Handle legacy string-based connection test for backward compatibility
    if (typeof requestOrConnectionString === 'string') {
      return this.api.post<{ success: boolean }>('connections/test', {
        connectionString: requestOrConnectionString,
        providerType: ProviderType.AzureServiceBus
      });
    }

    // Handle provider-specific connection test
    return this.api.post<{ success: boolean }>('connections/test', requestOrConnectionString);
  }

  /**
   * Tests a connection using a full ServiceBusConnection object.
   * Extracts the appropriate provider-specific configuration from the connection.
   *
   * @param connection - The connection to test
   * @returns Observable with test result
   */
  testConnectionFromConfig(connection: Partial<ServiceBusConnection>): Observable<{ success: boolean }> {
    const request: TestConnectionRequest = {
      providerType: connection.providerType ?? ProviderType.AzureServiceBus
    };

    if (connection.providerType === ProviderType.RabbitMQ) {
      request.hostName = connection.hostName;
      request.port = connection.port;
      request.userName = connection.userName;
      request.password = connection.password;
      request.virtualHost = connection.virtualHost;
      request.managementPort = connection.managementPort;
    } else {
      request.connectionString = connection.connectionString;
    }

    return this.testConnection(request);
  }

  /**
   * Registers what must end before the API switches or drops its broker connection. It runs when
   * connect, disconnect or clearAllData is called, and the request waits for it. When that request
   * fails the status is read again, because the API may have switched before it failed.
   */
  onBeforeSwitch(hook: () => Promise<void>): void {
    this.beforeSwitch = hook;
  }

  private afterSwitchHook<T>(request: () => Observable<T>): Observable<T> {
    return from(this.beforeSwitch()).pipe(
      switchMap(request),
      catchError(error => {
        this.refreshStatus();
        return throwError(() => error);
      })
    );
  }

  /**
   * Registers what must end before one connection is closed while others stay open: it is given the id of the
   * connection about to close, and the request waits for it. It is given null before another connection becomes the
   * active one while the active one has no stored id, for what runs on no named connection.
   */
  onBeforeClose(hook: (connectionId: string | null) => Promise<void>): void {
    this.beforeClose = hook;
  }

  /** What runs on no named connection follows the active broker, so it ends before the active broker changes. */
  private afterUnnamedEnds<T>(request: () => Observable<T>): Observable<T> {
    return this.currentConnectionId ? request() : from(this.beforeClose(null)).pipe(switchMap(request));
  }

  /**
   * Opens a stored connection and makes it the active one. The connections already open stay open, so no run of a
   * named connection is stopped first; the status it publishes says so in `othersKept`.
   */
  connect(id: string): Observable<ConnectionStatus> {
    return this.afterUnnamedEnds(() => this.api.post<ConnectionStatus>(`${apiPath`connections/${id}/connect`}?keepOthers=true`, {})).pipe(
      catchError(error => {
        this.readStatus(true).subscribe({ error: () => undefined });
        this.refreshOpen();
        return throwError(() => error);
      }),
      tap(status => {
        this.currentConnectionId = status.connected ? id : null;
        this.connectionStatusSubject.next({ ...status, othersKept: true });
        this.refreshOpen();
      })
    );
  }

  /** Makes another open connection the active one. Nothing is closed and no run of a named connection is stopped. */
  activate(id: string): Observable<ConnectionStatus> {
    return this.afterUnnamedEnds(() => this.api.post<ConnectionStatus>(apiPath`connections/${id}/activate`, {})).pipe(
      tap(status => {
        this.currentConnectionId = status.connected ? id : null;
        this.connectionStatusSubject.next({ ...status, othersKept: true });
        this.refreshOpen();
      })
    );
  }

  /**
   * Closes the active connection. When another stays open the API makes it the active one, its status is read, and
   * only what runs on the closed one ends first; otherwise everything that runs ends first.
   */
  disconnect(): Observable<ConnectionStatus> {
    const closing = this.currentConnectionId;
    const othersStay = !!closing && this.open().some(o => !!o.connectionId && o.connectionId !== closing);
    const request = () => this.api.post<ConnectionStatus>('connections/disconnect', {});
    const sent = othersStay
      ? from(this.beforeClose(closing)).pipe(switchMap(request), catchError(error => {
          this.readStatus(true).subscribe({ error: () => undefined });
          return throwError(() => error);
        }))
      : this.afterSwitchHook(request);
    return sent.pipe(
      switchMap(status => status.connected ? this.readStatus(othersStay) : of(status).pipe(tap(() => {
        this.currentConnectionId = null;
        this.connectionStatusSubject.next(status);
      }))),
      tap(() => this.refreshOpen())
    );
  }

  /**
   * Closes one open connection and leaves the others. The active one goes the way of {@link disconnect}; another
   * ends what runs on it first, and the active connection and its status stay as they are.
   */
  disconnectOne(id: string): Observable<unknown> {
    if (id === this.currentConnectionId) return this.disconnect();
    return from(this.beforeClose(id)).pipe(
      switchMap(() => this.api.post<unknown>(apiPath`connections/${id}/disconnect`, {})),
      tap({ next: () => this.refreshOpen(), error: () => this.refreshOpen() })
    );
  }

  deleteConnection(id: string): Observable<void> {
    return this.api.delete<void>(apiPath`connections/${id}`);
  }

  /**
   * Reads the status again. The stored connection this app connected is forgotten when the API is
   * no longer connected, or is connected to another target than the one that connect answered, as
   * after a switch that failed half-way: its environment would then name the wrong broker.
   */
  refreshStatus(): void {
    this.readStatus().subscribe();
  }

  /** Reads the status from the API without publishing it, for a caller that waits for it to change. */
  peekStatus(): Observable<ConnectionStatus> {
    return this.api.get<ConnectionStatus>('connections/status');
  }

  /**
   * Reads the status from the API and publishes it, with the same rule as {@link refreshStatus};
   * when the API is connected and names the stored connection that is active, that id is taken.
   * `othersKept` marks a read after something that closed no connection, such as a connect that failed.
   */
  readStatus(othersKept = false): Observable<ConnectionStatus> {
    const connectedTarget = this.connectionStatusSubject.value.namespace;
    return this.api.get<ConnectionStatus>('connections/status').pipe(tap(status => {
      if (status.connected && status.connectionId) {
        this.currentConnectionId = status.connectionId;
      } else if (!status.connected || status.namespace !== connectedTarget) {
        this.currentConnectionId = null;
      }
      this.connectionStatusSubject.next(othersKept ? { ...status, othersKept: true } : status);
    }));
  }

  /**
   * Gets whether there is currently an active connection.
   */
  get isConnected(): boolean {
    return this.connectionStatusSubject.value.connected;
  }

  /**
   * Gets the current connection target identifier.
   * Returns namespace for Azure Service Bus, or host for RabbitMQ.
   */
  get currentNamespace(): string | undefined {
    return this.connectionStatusSubject.value.namespace;
  }

  /**
   * Gets the provider type of the current active connection.
   * Returns undefined if no connection is active.
   */
  get currentProviderType(): ProviderType | undefined {
    return this.connectionStatusSubject.value.providerType;
  }

  /**
   * Gets the current connection target display string.
   * Returns namespace for Azure Service Bus, or host:port for RabbitMQ.
   */
  get currentTarget(): string | undefined {
    return this.connectionStatusSubject.value.namespace;
  }

  // =========================================================================
  // Provider Discovery Methods
  // =========================================================================

  /**
   * Gets the list of available messaging providers from the API.
   * Note: For reactive provider state management, prefer using ProviderService.
   */
  getProviders(): Observable<ProviderInfo[]> {
    return this.api.get<ProviderInfo[]>('connections/providers');
  }

  /**
   * Gets the capabilities for a specific provider type.
   * Note: For cached capability access, prefer using ProviderService.
   *
   * @param providerType - The provider type to get capabilities for
   */
  getProviderCapabilities(providerType: ProviderType): Observable<ProviderCapabilities> {
    return this.api.get<ProviderCapabilities>(apiPath`connections/providers/${providerType}/capabilities`);
  }

  exportConfiguration(includeSecrets: boolean = false): Observable<any> {
    const endpoint = includeSecrets ? 'connections/export?includeSecrets=true' : 'connections/export';
    return this.api.post<any>(endpoint, null);
  }

  importConfiguration(jsonData: string): Observable<{ message: string }> {
    return this.api.post<{ message: string }>('connections/import', { configurationJson: jsonData });
  }

  exportFullConfiguration(includeSecrets: boolean = false): Observable<any> {
    const endpoint = includeSecrets ? 'connections/export-full?includeSecrets=true' : 'connections/export-full';
    return this.api.post<any>(endpoint, null);
  }

  /** Asks the API what an import-full of this file would add and update; nothing is written. */
  previewImport(jsonData: string): Observable<ImportPreview> {
    return this.api.post<ImportPreview>('connections/import/preview', { configurationJson: jsonData });
  }

  importFullConfiguration(jsonData: string): Observable<{ message: string }> {
    return this.api.post<{ message: string }>('connections/import-full', { configurationJson: jsonData });
  }

  clearAllData(): Observable<{ message: string; connectionsDeleted: number; groupsDeleted: number }> {
    return this.afterSwitchHook(() => this.api.delete<{ message: string; connectionsDeleted: number; groupsDeleted: number }>('connections/clear-all'));
  }
}
