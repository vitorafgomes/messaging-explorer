import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BehaviorSubject, of, throwError } from 'rxjs';
import { ConnectionService } from './connection.service';
import { DeadLetterNotificationService } from './dead-letter-notification.service';
import { MonitoringService } from './monitoring.service';
import { OtherConnectionsAlertsService } from './other-connections-alerts.service';

describe('the bell shows the dead-letter messages of every open connection', () => {
  const sub = (topicName: string, name: string, deadLetterMessageCount: number) => ({ topicName, name, deadLetterMessageCount });
  let snapshots: Record<string, unknown>;
  let connections: {
    open: ReturnType<typeof signal<{ connectionId: string | null; target: string }[]>>;
    connectionStatus$: BehaviorSubject<unknown>;
    currentConnectionId: string | null;
    getConnections: ReturnType<typeof vi.fn>;
  };
  let asked: string[];
  let bell: DeadLetterNotificationService;
  let service: OtherConnectionsAlertsService;

  beforeEach(() => {
    asked = [];
    snapshots = {};
    connections = {
      open: signal([{ connectionId: 'c1', target: 'a.example.net' }, { connectionId: 'c2', target: 'b.example.net' }, { connectionId: 'c3', target: 'c.example.net' }]),
      connectionStatus$: new BehaviorSubject<unknown>({ connected: true }),
      currentConnectionId: 'c1',
      getConnections: vi.fn(() => of([{ id: 'c2', name: 'orders-dev' }, { id: 'c3', name: 'orders-test' }]))
    };
    TestBed.configureTestingModule({
      providers: [
        { provide: ConnectionService, useValue: connections },
        { provide: MonitoringService, useValue: { on: (id: string) => ({ getSnapshot: () => { asked.push(id); return snapshots[id] instanceof Error ? throwError(() => snapshots[id]) : of({ snapshot: snapshots[id] ?? null }); } }) } }
      ]
    });
    bell = TestBed.inject(DeadLetterNotificationService);
    service = TestBed.inject(OtherConnectionsAlertsService);
  });

  it('reads the last poll of each open connection but the one the app works on, and lists their subscriptions with dead-letter messages, each with its connection', () => {
    snapshots['c2'] = { subscriptions: [sub('events', 'audit', 4), sub('events', 'quiet', 0)] };
    snapshots['c3'] = { subscriptions: [sub('orders', 'billing', 9)] };

    service.read();

    expect(asked).toStrictEqual(['c2', 'c3']);
    expect(bell.alerts()).toStrictEqual([
      { topicName: 'orders', subscriptionName: 'billing', deadLetterMessageCount: 9, connectionId: 'c3', connectionName: 'orders-test' },
      { topicName: 'events', subscriptionName: 'audit', deadLetterMessageCount: 4, connectionId: 'c2', connectionName: 'orders-dev' }
    ]);
  });

  it('lists the queues with dead-letter messages of the other open connections too', () => {
    snapshots['c2'] = { queues: [{ name: 'orders', deadLetterMessageCount: 7 }, { name: 'quiet', deadLetterMessageCount: 0 }], subscriptions: [sub('events', 'audit', 4)] };

    service.read();

    expect(bell.alerts()).toStrictEqual([
      { queueName: 'orders', topicName: '', subscriptionName: '', deadLetterMessageCount: 7, connectionId: 'c2', connectionName: 'orders-dev' },
      { topicName: 'events', subscriptionName: 'audit', deadLetterMessageCount: 4, connectionId: 'c2', connectionName: 'orders-dev' }
    ]);
  });

  it('they are listed beside the ones of the connection the app works on, the largest first, and the same names on two connections are two alerts', () => {
    bell.updateFromSubscriptions([{ topicName: 'events', name: 'audit', deadLetterMessageCount: 6 } as never]);
    snapshots['c2'] = { subscriptions: [sub('events', 'audit', 4)] };

    service.read();

    expect(bell.alerts().map(a => [a.connectionName ?? null, a.subscriptionName, a.deadLetterMessageCount])).toStrictEqual([[null, 'audit', 6], ['orders-dev', 'audit', 4]]);
    expect(bell.alertCount()).toBe(2);
  });

  it('a connection whose poll cannot be read, or has not answered yet, adds nothing and does not hide the others', () => {
    snapshots['c2'] = new Error('500');
    snapshots['c3'] = { subscriptions: [sub('orders', 'billing', 9)] };

    service.read();

    expect(bell.alerts().map(a => a.connectionId)).toStrictEqual(['c3']);
  });

  it('with one connection open nothing is asked and nothing of another connection is listed', () => {
    snapshots['c2'] = { subscriptions: [sub('events', 'audit', 4)] };
    service.read();
    connections.open.set([{ connectionId: 'c1', target: 'a.example.net' }]);
    asked = [];

    service.read();

    expect(asked).toStrictEqual([]);
    expect(bell.alerts()).toStrictEqual([]);
  });

  it('when the names cannot be read the alert names the broker of its connection', () => {
    connections.getConnections.mockReturnValue(throwError(() => new Error('500')));
    snapshots['c2'] = { subscriptions: [sub('events', 'audit', 4)] };

    service.read();

    expect(bell.alerts().find(a => a.connectionId === 'c2')?.connectionName).toBe('b.example.net');
  });
});
