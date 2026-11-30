import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { Observable, of, throwError } from 'rxjs';
import { ApiService } from '../../core/services';
import { HistoryHour, HistoryOperation, HistoryTotal } from '../settings/history.service';
import { MonitoringProcessed } from '../../core/models/monitoring.model';
import { MonitoringOperationsComponent } from './monitoring-operations.component';

const words = (node: Element | null | undefined) => (node?.textContent ?? '').replace(/\s+/g, ' ').trim();
const NOW = new Date(2026, 10, 24, 16, 0, 0);
const at = (daysAgo: number, hour: number, minute: number) => new Date(2026, 10, 24 - daysAgo, hour, minute, 0).toISOString();
const operation = (over: Partial<HistoryOperation> = {}): HistoryOperation =>
  ({ at: at(0, 15, 12), connection: 'Sales, test', kind: 'resubmit', entity: 'orders (dead-letter)', count: 900, leftBehind: 0, possibleDuplicates: 0, durationMs: 41_000, ...over });
const fail = (status: number, message?: string) => throwError(() => new HttpErrorResponse({ status, error: message ? { message } : null }));

describe('MonitoringOperationsComponent: the table "What this app did" of Monitoring', () => {
  let api: { get: ReturnType<typeof vi.fn> };

  async function render(answer: Observable<unknown> | { enabled: boolean; operations: HistoryOperation[]; totals?: HistoryTotal[] }, processed?: MonitoringProcessed | null, hours?: HistoryHour[] | Observable<unknown>) {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(NOW);
    api = {
      get: vi.fn((path: string): Observable<unknown> => {
        if (path === 'history/hours') return hours instanceof Observable ? hours : hours ? of({ enabled: true, hours }) : throwError(() => new HttpErrorResponse({ status: 404 }));
        return answer instanceof Observable ? answer : of(answer);
      }),
    };
    await TestBed.configureTestingModule({ imports: [MonitoringOperationsComponent], providers: [{ provide: ApiService, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(MonitoringOperationsComponent);
    const el = fixture.nativeElement as HTMLElement;
    const refresh = async () => { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); };
    fixture.componentRef.setInput('at', '2026-11-24T16:00:00Z');
    if (processed !== undefined) fixture.componentRef.setInput('processed', processed);
    await refresh();
    const cards = () => Array.from(el.querySelectorAll('.card')).map(card => Array.from(card.children).map(words));
    const rows = () => Array.from(el.querySelectorAll('tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(words));
    return { fixture, el, refresh, rows, cards };
  }

  afterEach(() => {
    vi.useRealTimers();
    vi.clearAllMocks();
  });

  it('draws one row per operation under "What this app did": when, operation, entity, messages, left behind and result', async () => {
    const { el, rows } = await render({
      enabled: true,
      operations: [
        operation({ kind: 'auto resubmit' }),
        operation({ at: at(0, 14, 40), entity: 'order-events / warehouse (dead-letter)', count: 312, leftBehind: 3, possibleDuplicates: 3, durationMs: 800 }),
        operation({ at: at(0, 11, 5), kind: 'delete', entity: 'billing/invoices', count: 200, durationMs: 300 }),
        operation({ at: at(0, 8, 31), kind: 'move', entity: 'orders to orders-retry', count: 22, durationMs: 999 }),
        operation({ at: at(1, 19, 2), kind: 'purge', entity: 'audit (dead-letter)', count: 1480, durationMs: 2400 }),
        operation({ at: at(1, 18, 0), kind: 'purge', entity: 'audit', count: null, durationMs: 2400 }),
        operation({ at: at(15, 9, 7), kind: 'send', entity: 'orders', connection: 'Local RabbitMQ', count: 1480, leftBehind: 5, possibleDuplicates: 2, durationMs: 100 }),
      ],
    });

    expect(words(el.querySelector('section[aria-label="What this app did"] h3'))).toBe('What this app did');
    expect(Array.from(el.querySelectorAll('thead th')).map(words)).toStrictEqual(['When', 'Operation', 'Entity', 'Messages', 'Left behind', 'Result']);
    expect(rows()).toStrictEqual([
      ['Today 15:12', 'Auto resubmit', 'orders (dead-letter)', '900', '0', 'Done in 41 s'],
      ['Today 14:40', 'Resubmit', 'order-events / warehouse (dead-letter)', '312', '3', '3 possible duplicates, not retried'],
      ['Today 11:05', 'Delete', 'billing/invoices', '200', '0', 'Done'],
      ['Today 08:31', 'Move', 'orders to orders-retry', '22', '0', 'Done'],
      ['Yesterday 19:02', 'Purge', 'audit (dead-letter)', '1,480', '0', 'Done, confirmed by typing the name'],
      ['Yesterday 18:00', 'Purge', 'audit', 'Not counted', '0', 'Done, confirmed by typing the name'],
      ['Nov 9, 09:07', 'Send', 'orders', '1,480', '5', '3 failed, 2 possible duplicates, not retried'],
    ]);
    expect(words(el.querySelector('section[aria-label="What this app did"] .note'))).toBe('One row per operation. No message body, property or secret is recorded.');
    expect(words(el)).not.toContain('Design, not built');
    expect(api.get.mock.calls).toStrictEqual([['history/operations'], ['history/hours']]);
  });

  /** The 24 hours that end with 16:00 of the day of the test, local time, each with what the test gives it. */
  const day = (values: Record<number, { broker?: number | null; app?: number }>, broker: number | null = 0): HistoryHour[] =>
    Array.from({ length: 24 }, (_, i) => ({ start: new Date(2026, 10, 23, 17 + i, 0, 0).toISOString(), broker: values[i]?.broker === undefined ? broker : values[i].broker!, app: values[i]?.app ?? 0 }));

  const TOTALS: HistoryTotal[] = [
    { kind: 'resubmit', count: 1000, leftBehind: 1 }, { kind: 'auto resubmit', count: 640, leftBehind: 2 }, { kind: 'delete', count: 200, leftBehind: 0 }, { kind: 'move', count: 22, leftBehind: 0 },
    { kind: 'send', count: 75, leftBehind: 1 }, { kind: 'purge', count: 0, leftBehind: 0 },
  ];
  const COUNT_NOTE = 'A count is what waits now; it rises and falls with what arrives and what leaves, so it is never used to work out how many were processed. With the history off in Settings, Data, these numbers cover only this session.';
  const BROKER_NOTE = 'RabbitMQ: management statistics. Azure Service Bus: Azure Monitor, or "Not available from this broker".';

  it('under "Processed" one card says what the broker counted and the other what this app did in the last 24 hours', async () => {
    const { el, cards } = await render({ enabled: true, operations: [], totals: TOTALS }, { acknowledged: 99999, perMinute: 33.52 }, day({ 21: { broker: 3900 } }, 100));

    expect(words(el.querySelector('section[aria-label="Processed"] h3'))).toBe('Processed, last 24 hours');
    expect(cards()).toStrictEqual([
      ['Counted by the broker', '6,200', 'acknowledged deliveries, 33.5 per minute now', BROKER_NOTE],
      ['Done by this app', '1,862', 'resubmitted 1,640, deleted 200, moved 22', 'This app\'s own record. 4 left behind.'],
    ]);
    expect(words(el.querySelector('section[aria-label="Processed"] .note'))).toBe(COUNT_NOTE);
    expect(words(el.querySelector('section[aria-label="Processed"]'))).not.toContain('Design, not built');
  });

  it('a broker that does not count what was processed says "Not available from this broker", never a zero', async () => {
    const { cards } = await render({ enabled: true, operations: [], totals: [] }, null);

    expect(cards()[0]).toStrictEqual(['Counted by the broker', 'Not available from this broker', BROKER_NOTE]);
    expect(cards()[1]).toStrictEqual(['Done by this app', '0', 'resubmitted 0, deleted 0, moved 0', 'This app\'s own record. 0 left behind.']);
  });

  it('with the history off the cards read the same; the note under them says what the numbers cover', async () => {
    const { cards } = await render({ enabled: false, operations: [], totals: [{ kind: 'delete', count: 5, leftBehind: 2 }] }, { acknowledged: 0, perMinute: 0 });

    expect(cards()[0].slice(1, 3)).toStrictEqual(['0', 'acknowledged deliveries, 0 per minute now']);
    expect(cards()[1]).toStrictEqual(['Done by this app', '5', 'resubmitted 0, deleted 5, moved 0', 'This app\'s own record. 2 left behind.']);
  });

  it('an API that answers no totals still draws the broker card and counts nothing for this app', async () => {
    const { cards } = await render({ enabled: true, operations: [] }, { acknowledged: 7, perMinute: 1 });
    expect(cards().map(c => c[1])).toStrictEqual(['0', '0']);
  });

  it('draws the last 24 hours as bars per hour, the broker beside this app, with the first, the middle and the last hour named', async () => {
    const { el } = await render({ enabled: true, operations: [], totals: [] }, { acknowledged: 99999, perMinute: 2 },
      day({ 21: { broker: 3900 }, 22: { broker: 1200, app: 900 }, 23: { broker: 10, app: 22 } }));
    const figure = el.querySelector('section[aria-label="Processed"] figure')!;

    expect(Array.from(figure.querySelectorAll('figcaption > span')).map(words)).toStrictEqual(['Per hour', 'Counted by the broker', 'Done by this app']);
    expect(figure.querySelector('svg')!.getAttribute('role')).toBe('img');
    expect(figure.querySelector('svg')!.getAttribute('aria-label'))
      .toBe('Bars for each of the last 24 hours: the broker count peaks at 3,900 around 14:00 and this app\'s operations at 900 around 15:00');
    expect(figure.querySelectorAll('rect.broker').length, 'one bar per hour the broker counted something').toBe(3);
    expect(figure.querySelectorAll('rect.app').length, 'one bar per hour this app did something').toBe(2);
    expect(figure.querySelector('rect.broker')!.getAttribute('height'), 'the tallest bar fills the chart').toBe('88');
    expect(Array.from(figure.querySelectorAll('.axis span')).map(words)).toStrictEqual(['17:00 yesterday', '05:00', '16:00 today']);
    expect(words(figure)).not.toContain('Design, not built');
  });

  it('an hour with no count adds nothing: the card of the broker sums the hours that have one, never the count since the broker began', async () => {
    const { cards } = await render({ enabled: true, operations: [], totals: [] }, { acknowledged: 99999, perMinute: 2 }, day({ 3: { broker: null } }, 100));
    expect(cards()[0].slice(1, 3)).toStrictEqual(['2,300', 'acknowledged deliveries, 2 per minute now']);
  });

  it('when the broker has a count for only some of the 24 hours, the card says how many, so the sum is not read as a whole day', async () => {
    const { cards } = await render({ enabled: true, operations: [], totals: [] }, { acknowledged: 99999, perMinute: 2 }, day({ 3: { broker: null }, 4: { broker: null } }, 100));
    expect(cards()[0]).toStrictEqual(['Counted by the broker', '2,200', 'acknowledged deliveries, 2 per minute now', 'Counted in 22 of the last 24 hours.', BROKER_NOTE]);
  });

  it('a broker that gave no count and an app that ran nothing say so in the name of the chart and draw no bar', async () => {
    const { el } = await render({ enabled: true, operations: [], totals: [] }, null, day({}, null));
    const svg = el.querySelector('figure svg')!;
    expect(svg.getAttribute('aria-label')).toBe('Bars for each of the last 24 hours: the broker gave no count and this app ran no operation');
    expect(svg.querySelectorAll('rect').length).toBe(0);
  });

  it('a broker that counted and acknowledged nothing is said to have counted nothing, not to have given no count', async () => {
    const { el } = await render({ enabled: true, operations: [], totals: [] }, { acknowledged: 0, perMinute: 0 }, day({ 23: { broker: 0 } }, null));
    expect(el.querySelector('figure svg')!.getAttribute('aria-label')).toBe('Bars for each of the last 24 hours: the broker counted nothing and this app ran no operation');
  });

  it('hours that cannot be read say so under the cards, draw no chart, and the sentence goes with the next read', async () => {
    const { fixture, el, refresh, cards } = await render({ enabled: true, operations: [], totals: [] }, { acknowledged: 7, perMinute: 1 }, fail(500, 'Could not read the Monitoring history.'));

    expect(words(el.querySelector('section[aria-label="Processed"] [role="alert"]'))).toBe('Could not read the last 24 hours. Could not read the Monitoring history.');
    expect(el.querySelector('figure')).toBeNull();
    expect(cards()[0][1], 'without the hours nothing is counted for the last 24 hours').toBe('0');

    api.get.mockImplementation((path: string) => path === 'history/hours' ? of({ enabled: true, hours: day({}) }) : of({ enabled: true, operations: [], totals: [] }));
    fixture.componentRef.setInput('at', '2026-11-24T16:00:30Z');
    await refresh();
    expect(el.querySelector('section[aria-label="Processed"] [role="alert"]')).toBeNull();
    expect(el.querySelector('figure')).not.toBeNull();
  });

  it('an API without the hours draws the cards and no chart', async () => {
    const { el, cards } = await render({ enabled: true, operations: [], totals: [] }, { acknowledged: 7, perMinute: 1 });
    expect(el.querySelector('figure')).toBeNull();
    expect(cards().length).toBe(2);
  });

  it('says one failed and one possible duplicate in the singular', async () => {
    const { rows } = await render({ enabled: true, operations: [operation({ leftBehind: 1 }), operation({ leftBehind: 1, possibleDuplicates: 1 })] });
    expect(rows().map(r => r[5])).toStrictEqual(['1 failed', '1 possible duplicate, not retried']);
  });

  it('with no operation it draws no table and says what will show here', async () => {
    const { el } = await render({ enabled: true, operations: [] });
    expect(el.querySelector('table')).toBeNull();
    expect(words(el.querySelector('.empty'))).toBe('Nothing yet. A resubmit, delete, move, purge or send run from this app shows here.');
  });

  it('reads the operations again each time the counts are read, and not when nothing was read', async () => {
    const { fixture, refresh } = await render({ enabled: true, operations: [] });
    fixture.componentRef.setInput('at', '2026-11-24T16:00:00Z');
    await refresh();
    expect(api.get).toHaveBeenCalledTimes(2);

    fixture.componentRef.setInput('at', '2026-11-24T16:00:30Z');
    await refresh();
    expect(api.get).toHaveBeenCalledTimes(4);
  });

  it('a read that fails says so with the API\'s sentence, keeps the rows it had, and clears the sentence on the next read', async () => {
    const { fixture, el, refresh, rows } = await render({ enabled: true, operations: [operation()] });
    api.get.mockReturnValue(fail(500, 'Could not read the Monitoring history.'));
    fixture.componentRef.setInput('at', '2026-11-24T16:00:30Z');
    await refresh();

    expect(words(el.querySelector('section[aria-label="What this app did"] [role="alert"]'))).toBe('Could not read what this app did. Could not read the Monitoring history.');
    expect(rows().length, 'the rows read before stay').toBe(1);

    api.get.mockReturnValue(of({ enabled: true, operations: [] }));
    fixture.componentRef.setInput('at', '2026-11-24T16:01:00Z');
    await refresh();
    expect(el.querySelector('[role="alert"]')).toBeNull();
  });

  it('an API that answers 404 for the route draws nothing', async () => {
    const { el } = await render(fail(404));
    expect(words(el)).toBe('');
  });
});
