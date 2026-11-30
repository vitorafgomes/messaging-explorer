import { DestroyRef, Injectable, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, catchError, forkJoin, map, of, timer } from 'rxjs';
import { ConnectionService } from './connection.service';
import { DeadLetterAlert, DeadLetterNotificationService } from './dead-letter-notification.service';
import { MonitoringService } from './monitoring.service';

/** How often the polls of the other open connections are read for the bell. */
const READ_EVERY_MS = 30_000;

/**
 * Gives the bell the dead-letter messages of the open connections the app does not work on: the queues and the subscriptions
 * with dead-letter messages in the last poll the API made of each. It asks no broker itself. A connection whose poll
 * cannot be read adds nothing.
 */
@Injectable({ providedIn: 'root' })
export class OtherConnectionsAlertsService {
  private readonly connections = inject(ConnectionService);
  private readonly monitoring = inject(MonitoringService);
  private readonly bell = inject(DeadLetterNotificationService);
  private readonly destroyRef = inject(DestroyRef);
  private watching = false;

  /** Reads now, then every 30 seconds and whenever the connection the app works on changes. */
  watch(): void {
    if (this.watching) return;
    this.watching = true;
    timer(0, READ_EVERY_MS).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.read());
    this.connections.connectionStatus$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.read());
  }

  /** Reads the last poll of each other open connection once and gives the bell what it holds. */
  read(): void {
    const others = (this.connections.open?.() ?? []).filter(open => !!open.connectionId && open.connectionId !== this.connections.currentConnectionId);
    if (others.length === 0) {
      this.bell.setOthers([]);
      return;
    }

    const names: Observable<Map<string, string>> = this.connections.getConnections().pipe(
      map(all => new Map(all.map(connection => [connection.id, connection.name]))),
      catchError(() => of(new Map<string, string>())));
    const alerts = others.map(open => this.monitoring.on(open.connectionId!).getSnapshot().pipe(
      map(status => [
        ...(status.snapshot?.queues ?? []).map(q => ({ queueName: q.name, topicName: '', subscriptionName: '', deadLetterMessageCount: q.deadLetterMessageCount })),
        ...(status.snapshot?.subscriptions ?? []).map(s => ({ topicName: s.topicName, subscriptionName: s.name, deadLetterMessageCount: s.deadLetterMessageCount }))
      ].filter(found => found.deadLetterMessageCount > 0).map(found => ({ open, found }))),
      catchError(() => of([]))));
    forkJoin([names, forkJoin(alerts)]).subscribe(([known, found]) => this.bell.setOthers(found.flat().map(({ open, found: alert }): DeadLetterAlert => ({
      ...alert,
      connectionId: open.connectionId!,
      connectionName: known.get(open.connectionId!) ?? open.target
    }))));
  }
}
