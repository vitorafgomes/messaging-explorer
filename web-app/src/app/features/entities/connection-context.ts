import { Signal, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Observable, catchError, defer, forkJoin, map, of } from 'rxjs';
import { ConnectionGroupService, ConnectionService, injectConnectionId } from '../../core/services';
import { EnvironmentMark } from '../../shared/environment-line.component';

/** What a confirmation says about where a change lands. */
export interface ConnectionContext {
  connection: string;
  /** Where a change lands, as the environment line says it: the client, or the connection when it has none, and the target. */
  where: string;
  environment: string;
  /** The environment of the stored connection this app connected; absent while it is not known. */
  mark?: EnvironmentMark;
}

const NOT_KNOWN = 'Environment not known';
const NOT_CONNECTED = 'not connected';

/**
 * A connection with its client and environment group, read on subscribe: the one `connectionId`
 * names, else the active one. The environment is named only for a stored connection, never guessed; a failed read
 * leaves it "not known". The broker of a connection that is not the active one is read from the open connections,
 * never taken from the active one.
 */
export function readConnectionContext(connections: ConnectionService, groupService: ConnectionGroupService, connectionId?: string | null): Observable<ConnectionContext> {
  return defer(() => {
    const id = connectionId ?? connections.currentConnectionId;
    const active = !id || id === connections.currentConnectionId;
    const activeTarget = connections.currentTarget ?? 'No connection';
    const unknown = (target: string): ConnectionContext => ({ connection: target, where: target, environment: NOT_KNOWN });
    if (!id) return of(unknown(activeTarget));
    const target$ = active
      ? of(activeTarget)
      : connections.getOpenConnections().pipe(map(open => open.find(o => o.connectionId === id)?.target ?? NOT_CONNECTED));
    return forkJoin([connections.getConnections(), groupService.getGroups(), target$]).pipe(
      map(([all, groups, target]): ConnectionContext => {
        const stored = all.find(c => c.id === id);
        if (!stored) return unknown(target);
        const names = [stored.clientId, stored.environmentId]
          .map(groupId => groups.find(g => g.id === groupId)?.name)
          .filter((name): name is string => !!name);
        const environment = groups.find(g => g.id === stored.environmentId);
        const client = groups.find(g => g.id === stored.clientId);
        return {
          connection: `${stored.name} (${target})`,
          where: `${client?.name ?? stored.name} (${target})`,
          environment: names.length ? names.join(' / ') : 'No environment',
          mark: { name: environment?.name ?? null, isProduction: !!environment?.isProduction }
        };
      }),
      catchError(() => of(unknown(active ? activeTarget : NOT_CONNECTED)))
    );
  });
}

/**
 * {@link readConnectionContext} once, as a signal, for the connection a dialog was opened for, else the active one;
 * call it in an injection context.
 */
export function connectionContext(): Signal<ConnectionContext> {
  const connections = inject(ConnectionService);
  const id = injectConnectionId();
  const target = !id || id === connections.currentConnectionId ? connections.currentTarget ?? 'No connection' : NOT_CONNECTED;
  return toSignal(readConnectionContext(connections, inject(ConnectionGroupService), id),
    { initialValue: { connection: target, where: target, environment: 'Reading environment' } });
}
