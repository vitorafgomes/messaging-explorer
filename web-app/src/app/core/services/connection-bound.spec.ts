import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Observable, of } from 'rxjs';
import { ApiService } from './api.service';
import { QueueService } from './queue.service';
import { TopicService } from './topic.service';
import { SessionService } from './session.service';
import { DefinitionsService } from './definitions.service';
import { MonitoringService } from './monitoring.service';
import { HistoryService } from '../../features/settings/history.service';
import { environment } from '../../../environments/environment';

describe('ApiService.for: a call that names the connection it acts on', () => {
  let api: ApiService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(ApiService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sends X-Connection-Id on every verb of a bound API, and a call that is not bound sends none', () => {
    const bound = api.for('c1');
    bound.get('queues').subscribe();
    bound.post('queues/orders/messages', { body: 'x' }).subscribe();
    bound.put('queues/orders', {}).subscribe();
    bound.patch('queues/orders', {}).subscribe();
    bound.delete('queues/orders/messages').subscribe();
    api.delete('queues/orders/deadletter').subscribe();

    const sent = http.match(() => true);
    expect(sent.map(r => [r.request.method, r.request.headers.get('X-Connection-Id')])).toStrictEqual([
      ['GET', 'c1'], ['POST', 'c1'], ['PUT', 'c1'], ['PATCH', 'c1'], ['DELETE', 'c1'], ['DELETE', null],
    ]);
    expect(sent[0].request.url.startsWith(`${environment.apiUrl}/queues?`)).toBe(true);
    expect(sent[1].request.body).toStrictEqual({ body: 'x' });
  });

  it('refuses to bind to no connection, since a call with an empty name would act on the active one', () => {
    for (const none of ['', '   ', undefined as unknown as string, null as unknown as string]) {
      expect(() => api.for(none), JSON.stringify(none)).toThrowError('A connection is required.');
    }
  });

  it('a failed call of a bound API is noted like any other', () => {
    const failures: unknown[] = [];
    api.failures.subscribe(f => failures.push(f));
    api.for('c1').delete('queues/orders/messages').subscribe({ error: () => undefined });
    http.expectOne(`${environment.apiUrl}/queues/orders/messages`).flush({ message: 'That connection is not open.' }, { status: 409, statusText: 'Conflict' });

    expect(failures).toStrictEqual([{ method: 'DELETE', endpoint: 'queues/orders/messages', status: 409 }]);
  });
});

describe('on(connection): the broker services sent to one open connection', () => {
  const verbs = ['get', 'post', 'put', 'patch', 'delete'] as const;
  const mock = () => Object.fromEntries(verbs.map(v => [v, vi.fn(() => of(null))])) as Record<(typeof verbs)[number], ReturnType<typeof vi.fn>>;
  let plain: ReturnType<typeof mock>;
  let bound: ReturnType<typeof mock>;
  let named: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    plain = mock();
    bound = mock();
    named = vi.fn(() => bound);
    TestBed.configureTestingModule({ providers: [{ provide: ApiService, useValue: { ...plain, for: named } }] });
  });

  const calls = (api: ReturnType<typeof mock>) => verbs.flatMap(v => api[v].mock.calls.map(c => `${v} ${c[0]}`));

  it.each([
    ['QueueService purge', () => TestBed.inject(QueueService).on('c1').purgeMessages('orders'), 'delete queues/orders/messages'],
    ['QueueService batch delete', () => TestBed.inject(QueueService).on('c1').deleteMessages('orders', [1]), 'post queues/orders/messages/delete-batch'],
    ['QueueService resubmit', () => TestBed.inject(QueueService).on('c1').resubmitDeadLetterMessages('orders', [1]), 'post queues/orders/deadletter/resubmit-batch'],
    ['QueueService send', () => TestBed.inject(QueueService).on('c1').sendMessage('orders', { body: 'x' } as never), 'post queues/orders/messages'],
    ['QueueService list', () => TestBed.inject(QueueService).on('c1').getQueues(), 'get queues'],
    ['TopicService purge', () => TestBed.inject(TopicService).on('c1').purgeMessages('events', 'audit'), 'delete topics/events/subscriptions/audit/messages'],
    ['TopicService list', () => TestBed.inject(TopicService).on('c1').getTopics(), 'get topics'],
    ['SessionService list', () => TestBed.inject(SessionService).on('c1').list({ queueName: 'orders' }), 'get queues/orders/sessions?maxMessages=1000'],
    ['DefinitionsService properties', () => TestBed.inject(DefinitionsService).on('c1').properties(), 'get namespace/properties'],
    ['MonitoringService snapshot', () => TestBed.inject(MonitoringService).on('c1').getSnapshot(), 'get monitoring/snapshot'],
    ['HistoryService hours', () => TestBed.inject(HistoryService).on('c1').hours(), 'get history/hours'],
  ])('%s goes to the named connection and nothing goes to the active one', (_name, call, expected) => {
    (call() as Observable<unknown>).subscribe({ error: () => undefined });

    expect(named).toHaveBeenCalledWith('c1');
    expect(calls(plain), 'nothing was sent without the connection').toStrictEqual([]);
    expect(calls(bound).length).toBe(1);
    if (expected) expect(calls(bound)[0]).toBe(expected);
  });

  it('the service itself is left as it was: a call not made through on() still goes without a connection', () => {
    const queues = TestBed.inject(QueueService);
    queues.on('c1');
    queues.purgeMessages('orders').subscribe();

    expect(calls(plain)).toStrictEqual(['delete queues/orders/messages']);
    expect(calls(bound)).toStrictEqual([]);
  });

  it('two connections bound from one service do not share where they send', () => {
    const second = mock();
    named.mockImplementation((id: string) => (id === 'c1' ? bound : second));
    const queues = TestBed.inject(QueueService);
    const [a, b] = [queues.on('c1'), queues.on('c2')];

    b.purgeMessages('orders').subscribe();
    a.purgeDeadLetterMessages('orders').subscribe();

    expect(calls(bound)).toStrictEqual(['delete queues/orders/deadletter']);
    expect(calls(second)).toStrictEqual(['delete queues/orders/messages']);
  });
});
