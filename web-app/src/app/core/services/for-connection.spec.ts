import { Injectable } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA } from '@angular/material/dialog';
import { ConnectionService } from './connection.service';
import { SELECTION_CONNECTION, forConnection, injectFor, injectForSelection, injectSelectionData } from './for-connection';

@Injectable()
class Broker {
  readonly sentTo: string | null = null;
  on(connectionId: string): this {
    return Object.create(this, { sentTo: { value: connectionId } });
  }
}

describe('injectFor: a dialog keeps acting on the connection it was opened for', () => {
  function open(data: unknown, active: string | null) {
    const connections = { currentConnectionId: active };
    TestBed.configureTestingModule({
      providers: [Broker, { provide: ConnectionService, useValue: connections }, ...(data === undefined ? [] : [{ provide: MAT_DIALOG_DATA, useValue: data }])],
    });
    return { connections, broker: TestBed.runInInjectionContext(() => injectFor(Broker)) };
  }

  it('acts on the connection its data names, whatever is active', () => {
    expect(open({ connectionId: 'c2' }, 'c1').broker.sentTo).toBe('c2');
  });

  it('with no connection in its data, acts on the one active as it opens, and keeps it when another becomes active', () => {
    const { connections, broker } = open({ entityName: 'orders' }, 'c1');
    connections.currentConnectionId = 'c9';

    expect(broker.sentTo).toBe('c1');
  });

  it('outside a dialog it still takes the connection active at that moment', () => {
    expect(open(undefined, 'c1').broker.sentTo).toBe('c1');
  });

  it('with no connection known it is the service itself, which acts on the active connection', () => {
    const { broker } = open({ connectionId: null }, null);

    expect(broker.sentTo).toBeNull();
    expect(broker).toBe(TestBed.inject(Broker));
  });

  it('forConnection leaves a service that cannot be bound as it is', () => {
    const plain = { purge: () => 'done' };

    expect(forConnection(plain, 'c1')).toBe(plain);
    expect(forConnection(plain, null)).toBe(plain);
  });
});

describe('injectForSelection: a component of the panel acts on the connection of the entity the panel shows', () => {
  it('resolves the connection at each use, so the next entity shown is reached on its own connection', () => {
    let shown: string | null = 'c1';
    TestBed.configureTestingModule({ providers: [Broker, { provide: SELECTION_CONNECTION, useValue: () => shown }] });
    const [broker, data] = TestBed.runInInjectionContext(() => [injectForSelection(Broker), injectSelectionData()] as const);

    const first = [broker().sentTo, data()];
    shown = 'c2';
    const second = [broker().sentTo, data()];
    shown = null;

    expect(first).toStrictEqual(['c1', { connectionId: 'c1' }]);
    expect(second).toStrictEqual(['c2', { connectionId: 'c2' }]);
    expect([broker().sentTo, data()]).toStrictEqual([null, {}]);
  });

  it('outside a panel it is the service itself and names no connection', () => {
    TestBed.configureTestingModule({ providers: [Broker] });
    const [broker, data] = TestBed.runInInjectionContext(() => [injectForSelection(Broker), injectSelectionData()] as const);

    expect(broker()).toBe(TestBed.inject(Broker));
    expect(data()).toStrictEqual({});
  });
});
