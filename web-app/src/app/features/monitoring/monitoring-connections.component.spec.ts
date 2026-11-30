import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BehaviorSubject, of, throwError } from 'rxjs';
import { ConnectionService, MonitoringService } from '../../core/services';
import { MonitoringConnectionsComponent } from './monitoring-connections.component';

describe('MonitoringConnectionsComponent: Monitoring sees every open connection', () => {
  const text = (e: Element | null) => (e?.textContent ?? '').replace(/\s+/g, ' ').trim();
  const entity = (activeMessageCount: number, deadLetterMessageCount: number) => ({ activeMessageCount, deadLetterMessageCount });
  let snapshots: Record<string, unknown>;
  let connections: {
    open: ReturnType<typeof signal<{ connectionId: string | null; target: string }[]>>;
    connectionStatus$: BehaviorSubject<unknown>;
    currentConnectionId: string | null;
    getConnections: ReturnType<typeof vi.fn>;
    activate: ReturnType<typeof vi.fn>;
    refreshOpen: ReturnType<typeof vi.fn>;
  };

  function render(open: string[]) {
    connections = {
      open: signal(open.map(id => ({ connectionId: id, target: `${id}.example.net` }))),
      connectionStatus$: new BehaviorSubject<unknown>({ connected: true }),
      currentConnectionId: open[0] ?? null,
      getConnections: vi.fn(() => of([{ id: 'c1', name: 'orders-prod' }, { id: 'c2', name: 'orders-dev' }, { id: 'c3', name: 'orders-test' }])),
      activate: vi.fn(() => of({ connected: true })),
      refreshOpen: vi.fn()
    };
    TestBed.configureTestingModule({
      providers: [
        { provide: ConnectionService, useValue: connections },
        { provide: MonitoringService, useValue: { on: (id: string) => ({ getSnapshot: () => snapshots[id] instanceof Error ? throwError(() => snapshots[id]) : of({ snapshot: snapshots[id] ?? null }) }) } }
      ]
    });
    const fixture = TestBed.createComponent(MonitoringConnectionsComponent);
    fixture.componentRef.setInput('at', 't1');
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const rows = () => Array.from(el.querySelectorAll('tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(text));
    return { fixture, el, rows };
  }

  beforeEach(() => {
    snapshots = {
      c1: { queues: [entity(1200, 37), entity(4, 0)], subscriptions: [entity(12, 3)] },
      c2: { queues: [entity(8, 0)], subscriptions: [] },
      c3: null
    };
  });

  it('with one connection open it draws nothing', () => {
    const { el } = render(['c1']);
    expect(el.querySelector('section')).toBeNull();
  });

  it('with several open it lists each with what waits and what is dead-lettered on it, from its own last poll', () => {
    const { el, rows } = render(['c1', 'c2', 'c3']);

    expect(text(el.querySelector('h3'))).toBe('Connected brokers (3)');
    expect(Array.from(el.querySelectorAll('thead th')).map(text)).toStrictEqual(['Connection', 'Active', 'Dead-letter', 'Entities', '']);
    expect(rows()).toStrictEqual([
      ['orders-prod c1.example.net', '1,216', '40', '3', 'Shown below'],
      ['orders-dev c2.example.net', '8', '0', '1', 'Show'],
      ['orders-test c3.example.net', 'Waiting for its first poll', '', '', 'Show']
    ]);
  });

  it('a connection whose poll cannot be read says so on its row, and the others are still listed', () => {
    snapshots['c2'] = new Error('500');
    const { rows } = render(['c1', 'c2']);

    expect(rows()[1]).toStrictEqual(['orders-dev c2.example.net', 'Could not read its counts', '', '', 'Show']);
    expect(rows()[0][1]).toBe('1,216');
  });

  it('Show makes that connection the one the screen shows, and closes none', () => {
    const { el } = render(['c1', 'c2']);

    Array.from(el.querySelectorAll<HTMLButtonElement>('tbody button')).find(b => text(b) === 'Show')!.click();

    expect(connections.activate.mock.calls).toStrictEqual([['c2']]);
  });

  it('Show on a connection that is no longer open says so and reads the open connections again', () => {
    const { fixture, el } = render(['c1', 'c2']);
    connections.activate.mockReturnValue(throwError(() => ({ status: 404 })));

    Array.from(el.querySelectorAll<HTMLButtonElement>('tbody button')).find(b => text(b) === 'Show')!.click();
    fixture.detectChanges();

    expect(text(el.querySelector('[role="alert"]'))).toBe('orders-dev is no longer connected.');
    expect(connections.refreshOpen).toHaveBeenCalledTimes(1);
  });

  it('the rows are read again each time the counts of the screen are read', () => {
    const { fixture, rows } = render(['c1', 'c2']);
    snapshots['c2'] = { queues: [entity(9, 5)], subscriptions: [] };

    fixture.componentRef.setInput('at', 't2');
    fixture.detectChanges();

    expect(rows()[1].slice(1, 3)).toStrictEqual(['9', '5']);
  });
});
