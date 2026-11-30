import { InjectionToken, Type, inject } from '@angular/core';
import { MAT_DIALOG_DATA } from '@angular/material/dialog';
import { ConnectionService } from './connection.service';

/** What a service that reaches a broker offers: a copy of itself whose calls go to one open connection. */
interface Bindable<T> {
  on(connectionId: string): T;
}

/**
 * A service's calls sent to one connection. With no connection known, the service as it is, whose calls act on the
 * active connection.
 */
export function forConnection<T extends object>(service: T, connectionId: string | null | undefined): T {
  const bindable = service as Partial<Bindable<T>>;
  return connectionId && typeof bindable.on === 'function' ? bindable.on(connectionId) : service;
}

/**
 * The broker service of the connection a dialog was opened for: the one its data names in `connectionId`, else the
 * connection that is active as the dialog opens. It is read once, so the dialog keeps acting on that connection
 * whatever is connected afterwards; the API refuses a call to a connection that is no longer open. Call it where
 * `inject` can be called.
 */
export function injectFor<T extends object>(type: Type<T>): T {
  return forConnection(inject(type), injectConnectionId());
}

/**
 * The connection a dialog was opened for, read once: the one its data names in `connectionId`, else the one active
 * as it opens; null when nothing is connected. A dialog hands it to whatever it starts or opens, so a run or a
 * second dialog stays on the same connection. Call it where `inject` can be called.
 */
export function injectConnectionId(): string | null {
  const data = inject(MAT_DIALOG_DATA, { optional: true }) as { connectionId?: string | null } | null;
  return data?.connectionId ?? inject(ConnectionService).currentConnectionId ?? null;
}

/**
 * The connection of the entity a panel shows, read each time it is asked. The panel provides it; a component drawn
 * outside one finds none.
 */
export const SELECTION_CONNECTION = new InjectionToken<() => string | null | undefined>('the connection of the selected entity');

/**
 * The broker service of the connection of the entity the panel shows, resolved at each use, since the panel shows one
 * entity after another. Outside a panel, the service itself. Call it where `inject` can be called.
 */
export function injectForSelection<T extends object>(type: Type<T>): () => T {
  const service = inject(type);
  const connection = inject(SELECTION_CONNECTION, { optional: true });
  return () => forConnection(service, connection?.());
}

/** The connection of the entity the panel shows, as the data of a dialog opened on it; nothing when it names none. */
export function injectSelectionData(): () => { connectionId?: string } {
  const connection = inject(SELECTION_CONNECTION, { optional: true });
  return () => {
    const connectionId = connection?.();
    return connectionId ? { connectionId } : {};
  };
}

/**
 * The broker of a connection as the app last read it: the active one's for no id or for the active id, else the one
 * the open connections name; undefined when that connection is not among them.
 */
export function targetOfConnection(connections: ConnectionService, connectionId: string | null | undefined): string | undefined {
  if (!connectionId || connectionId === connections.currentConnectionId) return connections.currentTarget;
  return connections.open().find(open => open.connectionId === connectionId)?.target;
}
