import { TestBed } from '@angular/core/testing';
import { firstValueFrom, of, throwError } from 'rxjs';
import { ConnectionService } from './connection.service';
import { ApiService } from './api.service';
import { ProviderType, getProviderDisplayName } from '../models/provider.model';
import { getConnectionDisplayTarget } from '../models/connection.model';

describe('ConnectionService knows which stored connection is active', () => {
  let post: ReturnType<typeof vi.fn>;
  let get: ReturnType<typeof vi.fn>;
  let service: ConnectionService;

  beforeEach(() => {
    post = vi.fn();
    get = vi.fn(() => of({ connected: false }));
    TestBed.configureTestingModule({
      providers: [{ provide: ApiService, useValue: { get, post } }]
    });
    service = TestBed.inject(ConnectionService);
  });

  it('no connection is known at startup, when the status came from the API alone', () => {
    expect(service.currentConnectionId).toBeNull();
  });

  it('a successful connect remembers the id; a disconnect forgets it', async () => {
    post.mockReturnValueOnce(of({ connected: true, namespace: 'ns.example.net' }));
    await firstValueFrom(service.connect('c-1'));
    expect(service.currentConnectionId).toBe('c-1');

    post.mockReturnValueOnce(of({ connected: false }));
    await firstValueFrom(service.disconnect());
    expect(service.currentConnectionId).toBeNull();
  });

  it('a connect that fails keeps no id', async () => {
    post.mockReturnValueOnce(throwError(() => new Error('500')));
    await expect(firstValueFrom(service.connect('c-2'))).rejects.toThrow('500');

    expect(service.currentConnectionId).toBeNull();
  });

  it('a status read again that names another target forgets the stored connection, as after a switch that failed half-way', async () => {
    post.mockReturnValueOnce(of({ connected: true, namespace: 'a.example.net' }));
    await firstValueFrom(service.connect('c-a'));

    get.mockReturnValueOnce(of({ connected: true, namespace: 'a.example.net' }));
    service.refreshStatus();
    expect(service.currentConnectionId, 'the same target keeps the connection').toBe('c-a');

    get.mockReturnValueOnce(of({ connected: true, namespace: 'b.example.net' }));
    service.refreshStatus();
    expect(service.currentConnectionId, 'another target: the stored connection is no longer known').toBeNull();
  });

  it('takes the active stored connection from the status the API answers, after a reload with no connect of its own', () => {
    get.mockReturnValueOnce(of({ connected: true, namespace: 'localhost:5672', connectionId: 'c-2' }));
    service.refreshStatus();
    expect(service.currentConnectionId, 'the service takes the active id from the status').toBe('c-2');

    get.mockReturnValueOnce(of({ connected: true, namespace: 'localhost:5672', connectionId: 'c-3' }));
    service.refreshStatus();
    expect(service.currentConnectionId, 'the id the API names wins over the one the service knew').toBe('c-3');

    get.mockReturnValueOnce(of({ connected: false, connectionId: 'c-3' }));
    service.refreshStatus();
    expect(service.currentConnectionId, 'not connected: no stored connection is active').toBeNull();
  });

  it('a saved connection is announced, so its environment can be read again', async () => {
    const announced = vi.fn();
    service.saved$.subscribe(announced);
    post.mockReturnValueOnce(of({ id: 'c-1' }));
    await firstValueFrom(service.saveConnection({ name: 'x' }));
    expect(announced).toHaveBeenCalledTimes(1);
  });
});

describe('ConnectionService reads the provider of a stored connection as the API names it', () => {
  let get: ReturnType<typeof vi.fn>;
  let service: ConnectionService;

  beforeEach(() => {
    get = vi.fn(() => of({ connected: false }));
    TestBed.configureTestingModule({
      providers: [{ provide: ApiService, useValue: { get, post: vi.fn() } }]
    });
    service = TestBed.inject(ConnectionService);
  });

  it('the list shows Azure Service Bus and RabbitMQ with their targets, never Unknown Provider, when the API sends the provider by name', async () => {
    get.mockReturnValueOnce(of([
      { id: 'a', name: 'orders-servicebus', providerType: 'AzureServiceBus', namespace: 'sample.servicebus.windows.net' },
      { id: 'r', name: 'orders-rabbitmq', providerType: 'RabbitMQ', hostName: 'rabbit.example.net', port: 5672 }
    ]));

    const connections = await firstValueFrom(service.getConnections());

    expect(connections.map(c => getProviderDisplayName(c.providerType))).toStrictEqual(['Azure Service Bus', 'RabbitMQ']);
    expect(connections.map(getConnectionDisplayTarget)).toStrictEqual(['sample.servicebus.windows.net', 'rabbit.example.net:5672']);
  });

  it('a connection that signs in shows its fully qualified namespace as its target, never Unknown', () => {
    expect(getConnectionDisplayTarget({ id: 's', name: 'signin', providerType: ProviderType.AzureServiceBus, fullyQualifiedNamespace: 'sample.servicebus.windows.net' } as never))
      .toBe('sample.servicebus.windows.net');
  });

  it('one connection read by id is a RabbitMQ connection when the API names it so, so its edit opens the RabbitMQ form', async () => {
    get.mockReturnValueOnce(of({ id: 'r', name: 'orders-rabbitmq', providerType: 'RabbitMQ' }));

    const connection = await firstValueFrom(service.getConnection('r'));

    expect(connection.providerType).toBe(ProviderType.RabbitMQ);
  });
});

describe('ConnectionService keeps several connections open at the same time', () => {
  let post: ReturnType<typeof vi.fn>;
  let get: ReturnType<typeof vi.fn>;
  let open: { connectionId: string; target: string; providerType: string; active: boolean }[];
  let service: ConnectionService;
  let beforeSwitch: ReturnType<typeof vi.fn>;
  let beforeClose: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    open = [];
    post = vi.fn();
    get = vi.fn((path: string) => path === 'connections/open' ? of({ connections: open }) : of({ connected: false }));
    TestBed.configureTestingModule({ providers: [{ provide: ApiService, useValue: { get, post } }] });
    service = TestBed.inject(ConnectionService);
    beforeSwitch = vi.fn(() => Promise.resolve());
    beforeClose = vi.fn(() => Promise.resolve());
    service.onBeforeSwitch(beforeSwitch as unknown as () => Promise<void>);
    service.onBeforeClose(beforeClose as unknown as (id: string | null) => Promise<void>);
  });

  const statuses = () => {
    const seen: unknown[] = [];
    service.connectionStatus$.subscribe(status => seen.push(status));
    return seen;
  };

  it('a connect adds to the connections already open: it asks the API to keep the others and stops nothing first', async () => {
    const seen = statuses();
    open = [{ connectionId: 'c-1', target: 'a.example.net', providerType: 'AzureServiceBus', active: true }];
    post.mockReturnValueOnce(of({ connected: true, namespace: 'a.example.net', connectionId: 'c-1' }));

    await firstValueFrom(service.connect('c-1'));

    expect(post).toHaveBeenCalledWith('connections/c-1/connect?keepOthers=true', {});
    expect(beforeSwitch).not.toHaveBeenCalled();
    expect(service.currentConnectionId).toBe('c-1');
    expect(seen.at(-1)).toStrictEqual({ connected: true, namespace: 'a.example.net', connectionId: 'c-1', othersKept: true });
    expect(service.open()).toStrictEqual(open);
    expect(service.isOpen('c-1')).toBe(true);
    expect(service.isOpen('c-2')).toBe(false);
  });

  it('making another open connection the active one posts activate, stops nothing and says the others were kept', async () => {
    const seen = statuses();
    post.mockReturnValueOnce(of({ connected: true, namespace: 'b.example.net', connectionId: 'c-2' }));

    await firstValueFrom(service.activate('c-2'));

    expect(post).toHaveBeenCalledWith('connections/c-2/activate', {});
    expect(beforeSwitch).not.toHaveBeenCalled();
    expect(beforeClose, 'no run of a named connection is stopped').not.toHaveBeenCalledWith(expect.any(String));
    expect(service.currentConnectionId).toBe('c-2');
    expect(seen.at(-1)).toStrictEqual({ connected: true, namespace: 'b.example.net', connectionId: 'c-2', othersKept: true });
  });

  it('closing a connection that is not the active one ends what runs on it first, posts its own disconnect and leaves the active one as it is', async () => {
    post.mockReturnValueOnce(of({ connected: true, namespace: 'a.example.net', connectionId: 'c-1' }));
    await firstValueFrom(service.connect('c-1'));
    const seen = statuses();
    post.mockReturnValueOnce(of({ connected: true, connectionId: 'c-1' }));

    await firstValueFrom(service.disconnectOne('c-2'));

    expect(beforeClose).toHaveBeenCalledWith('c-2');
    expect(beforeSwitch).not.toHaveBeenCalled();
    expect(post).toHaveBeenLastCalledWith('connections/c-2/disconnect', {});
    expect(service.currentConnectionId).toBe('c-1');
    expect(seen.length, 'the status was not published again: the active connection did not change').toBe(1);
  });

  it('closing the active connection while another stays open ends only what runs on it, and says the others were kept', async () => {
    open = [{ connectionId: 'c-1', target: 'a.example.net', providerType: 'AzureServiceBus', active: true }, { connectionId: 'c-2', target: 'b.example.net', providerType: 'RabbitMQ', active: false }];
    get.mockImplementation((path: string) => path === 'connections/open' ? of({ connections: open }) : of({ connected: true, namespace: 'b.example.net', connectionId: 'c-2' }));
    post.mockReturnValueOnce(of({ connected: true, namespace: 'a.example.net', connectionId: 'c-1' }));
    await firstValueFrom(service.connect('c-1'));
    beforeClose.mockClear();
    const seen = statuses();
    post.mockReturnValueOnce(of({ connected: true, connectionId: 'c-2' }));

    await firstValueFrom(service.disconnectOne('c-1'));

    expect(beforeClose.mock.calls).toStrictEqual([['c-1']]);
    expect(beforeSwitch, 'the runs of the connection that stays open are not stopped').not.toHaveBeenCalled();
    expect(post).toHaveBeenLastCalledWith('connections/disconnect', {});
    expect(service.currentConnectionId).toBe('c-2');
    expect(seen.at(-1)).toStrictEqual({ connected: true, namespace: 'b.example.net', connectionId: 'c-2', othersKept: true });
  });

  it('a connect or an activate made while the active connection has no stored id first ends what runs on no named connection', async () => {
    const order: string[] = [];
    beforeClose.mockImplementation((id: string | null) => { order.push(`ends the runs of ${id}`); return Promise.resolve(); });
    post.mockImplementation((path: string) => { order.push(path); return of({ connected: true, namespace: 'a.example.net' }); });

    await firstValueFrom(service.connect('c-1'));
    service.currentConnectionId = null;
    await firstValueFrom(service.activate('c-2'));

    expect(order).toStrictEqual(['ends the runs of null', 'connections/c-1/connect?keepOthers=true', 'ends the runs of null', 'connections/c-2/activate']);
  });

  it('closing the active connection goes the way a disconnect always went, and the connection the API makes active next is taken', async () => {
    post.mockReturnValueOnce(of({ connected: true, namespace: 'a.example.net', connectionId: 'c-1' }));
    await firstValueFrom(service.connect('c-1'));
    post.mockReturnValueOnce(of({ connected: true, target: 'a.example.net', connectionId: 'c-2' }));
    get.mockImplementation((path: string) => path === 'connections/open' ? of({ connections: [] }) : of({ connected: true, namespace: 'b.example.net', connectionId: 'c-2' }));

    await firstValueFrom(service.disconnectOne('c-1'));

    expect(beforeSwitch).toHaveBeenCalledTimes(1);
    expect(post).toHaveBeenLastCalledWith('connections/disconnect', {});
    expect(service.currentConnectionId).toBe('c-2');
    expect(service.currentNamespace).toBe('b.example.net');
  });

  it('a list of open connections that cannot be read keeps the one it had', async () => {
    open = [{ connectionId: 'c-1', target: 'a.example.net', providerType: 'AzureServiceBus', active: true }];
    post.mockReturnValueOnce(of({ connected: true, namespace: 'a.example.net', connectionId: 'c-1' }));
    await firstValueFrom(service.connect('c-1'));
    get.mockImplementation((path: string) => path === 'connections/open' ? throwError(() => new Error('500')) : of({ connected: true, namespace: 'a.example.net', connectionId: 'c-1' }));

    service.refreshOpen();

    expect(service.open().map(o => o.connectionId)).toStrictEqual(['c-1']);
  });
});

