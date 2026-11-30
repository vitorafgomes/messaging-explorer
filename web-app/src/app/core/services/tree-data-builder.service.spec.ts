import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { TreeDataBuilderService } from './tree-data-builder.service';
import { QueueService } from './queue.service';
import { TopicService } from './topic.service';
import { LoggerService } from './logger.service';
import { DeadLetterNotificationService } from './dead-letter-notification.service';
import { ConnectionService } from './connection.service';

let connections: { open: ReturnType<typeof signal<{ connectionId: string | null }[]>>; currentConnectionId: string | null };
beforeEach(() => {
  connections = { open: signal([{ connectionId: 'c-prod' }, { connectionId: 'c-dev' }]), currentConnectionId: 'c-prod' };
  TestBed.overrideProvider(ConnectionService, { useValue: connections });
});

describe('TreeDataBuilderService remembers the names of the tree it built last', () => {
  it('before a tree is built nothing is loaded; after, the queue and topic names are', () => {
    TestBed.configureTestingModule({
      providers: [
        { provide: QueueService, useValue: { getQueues: () => of([{ name: 'orders' }, { name: 'orders-retry' }]) } },
        {
          provide: TopicService,
          useValue: { getTopics: () => of([{ name: 'events', subscriptionCount: 1 }]), getSubscriptions: () => of([{ name: 'audit' }]) }
        },
        { provide: LoggerService, useValue: { log: () => undefined, error: () => undefined } },
        { provide: DeadLetterNotificationService, useValue: { updateFromSubscriptions: () => undefined } }
      ]
    });
    const builder = TestBed.inject(TreeDataBuilderService);
    expect(builder.loadedNames()).toStrictEqual({ queues: [], topics: [] });

    builder.buildTree().subscribe();

    expect(builder.loadedNames()).toStrictEqual({ queues: ['orders', 'orders-retry'], topics: ['events'] });
  });
});

describe('TreeDataBuilderService reports a failed load instead of an empty tree', () => {
  function builderWith(queues: () => any, topics: () => any) {
    const updateFromSubscriptions = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        { provide: QueueService, useValue: { getQueues: queues } },
        { provide: TopicService, useValue: { getTopics: topics, getSubscriptions: () => of([]) } },
        { provide: LoggerService, useValue: { log: () => undefined, error: () => undefined } },
        { provide: DeadLetterNotificationService, useValue: { updateFromSubscriptions } }
      ]
    });
    return { builder: TestBed.inject(TreeDataBuilderService), updateFromSubscriptions };
  }

  it('a queue list the API fails to return fails the tree, and the dead-letter alerts are not rebuilt from partial data', () => {
    const outage = new Error('503 Service Unavailable');
    const { builder, updateFromSubscriptions } = builderWith(
      () => throwError(() => outage),
      () => of([{ name: 'events', subscriptionCount: 0 }])
    );
    let received: unknown;
    let tree: unknown;

    builder.buildTree().subscribe({ next: t => (tree = t), error: e => (received = e) });

    expect(received).toBe(outage);
    expect(tree).toBeUndefined();
    expect(updateFromSubscriptions).not.toHaveBeenCalled();
  });

  it('a topic list the API fails to return fails the tree', () => {
    const outage = new Error('503 Service Unavailable');
    const { builder } = builderWith(() => of([{ name: 'orders' }]), () => throwError(() => outage));
    let received: unknown;

    builder.buildTree().subscribe({ error: e => (received = e) });

    expect(received).toBe(outage);
  });
});

describe('TreeDataBuilderService gives its counts only from a whole build', () => {
  function builderWith(subscriptions: () => any) {
    TestBed.configureTestingModule({
      providers: [
        { provide: QueueService, useValue: { getQueues: () => of([{ name: 'orders' }]) } },
        { provide: TopicService, useValue: { getTopics: () => of([{ name: 'events', subscriptionCount: 2 }]), getSubscriptions: subscriptions } },
        { provide: LoggerService, useValue: { log: () => undefined, error: () => undefined } },
        { provide: DeadLetterNotificationService, useValue: { updateFromSubscriptions: () => undefined } }
      ]
    });
    return TestBed.inject(TreeDataBuilderService);
  }

  it('after a whole build it counts queues, topics and subscriptions; before any build it gives none', () => {
    const builder = builderWith(() => of([{ name: 'audit' }, { name: 'billing' }]));
    expect(builder.wholeCounts(), 'nothing is counted before a build').toBeNull();

    builder.buildTree().subscribe();

    expect(builder.wholeCounts()).toStrictEqual({ queues: 1, topics: 1, subscriptions: 2 });
  });

  it('a topic whose subscriptions could not be read makes the counts unknown, never an undercount', () => {
    const builder = builderWith(() => throwError(() => new Error('boom')));

    builder.buildTree().subscribe();

    expect(builder.wholeCounts(), 'a missed subscription read is not counted as none').toBeNull();
  });
});

describe('TreeDataBuilderService reads the subscriptions of one topic on demand', () => {
  it('asks for the subscriptions of that topic and answers them as subscription nodes under it, with their counts', async () => {
    const getSubscriptions = vi.fn(() => of([{ name: 'warehouse', activeMessageCount: 4, deadLetterMessageCount: 2, status: 'Active' }]));
    TestBed.configureTestingModule({
      providers: [
        { provide: QueueService, useValue: {} },
        { provide: TopicService, useValue: { getSubscriptions } },
        { provide: LoggerService, useValue: { log: () => undefined, error: () => undefined } },
        { provide: DeadLetterNotificationService, useValue: {} }
      ]
    });
    const topic = { id: 'topic-order-events', name: 'order-events', type: 'topic', icon: 'topic', expandable: false, level: 1, children: [] } as never;

    const nodes = await new Promise<any[]>(done => TestBed.inject(TreeDataBuilderService).loadSubscriptions(topic).subscribe(done));

    expect(getSubscriptions).toHaveBeenCalledWith('order-events');
    expect(nodes.map(n => [n.id, n.type, n.level, n.data.topicName, n.data.deadLetterMessageCount, n.parent === topic]))
      .toStrictEqual([['subscription-order-events-warehouse', 'subscription', 2, 'order-events', 2, true]]);
  });
});

describe('TreeDataBuilderService names the pattern of a RabbitMQ exchange as the API sends it', () => {
  function build(topics: unknown[]) {
    TestBed.configureTestingModule({
      providers: [
        { provide: QueueService, useValue: { getQueues: () => of([]) } },
        { provide: TopicService, useValue: { getTopics: () => of(topics), getSubscriptions: () => of([]) } },
        { provide: LoggerService, useValue: { log: () => undefined, error: () => undefined } },
        { provide: DeadLetterNotificationService, useValue: { updateFromSubscriptions: () => undefined } }
      ]
    });
    let nodes: any[] = [];
    TestBed.inject(TreeDataBuilderService).buildTree().subscribe(tree => (nodes = tree.find(c => c.id === 'category-topics')?.children ?? []));
    return nodes.map(n => [n.name, n.data.patternDisplay]);
  }

  it('the provider and the pattern arrive by name ("RabbitMQ", "PubSub"), and the exchange is labelled Pub/Sub, Routing or Topics', () => {
    expect(build([
      { name: 'orders.dlx', providerType: 'RabbitMQ', exchangeType: 'fanout', subscriptionCount: 0, detectedPattern: { pattern: 'PubSub', confidence: 1, reason: 'fanout' } },
      { name: 'billing', providerType: 'RabbitMQ', exchangeType: 'direct', subscriptionCount: 0, detectedPattern: { pattern: 'Routing', confidence: 0.9, reason: 'direct' } },
      { name: 'orders', providerType: 'RabbitMQ', exchangeType: 'topic', subscriptionCount: 0, detectedPattern: { pattern: 'Topics', confidence: 0.9, reason: 'topic' } }
    ])).toStrictEqual([['orders.dlx', 'Pub/Sub'], ['billing', 'Routing'], ['orders', 'Topics']]);
  });

  it('an exchange with no detected pattern, or the pattern None, and an Azure topic carry no label', () => {
    expect(build([
      { name: 'plain', providerType: 'RabbitMQ', subscriptionCount: 0 },
      { name: 'none', providerType: 'RabbitMQ', subscriptionCount: 0, detectedPattern: { pattern: 'None', confidence: 0, reason: '' } },
      { name: 'events', providerType: 'AzureServiceBus', subscriptionCount: 0 }
    ])).toStrictEqual([['plain', undefined], ['none', undefined], ['events', undefined]]);
  });
});

describe('TreeDataBuilderService labels a RabbitMQ queue by how it is used', () => {
  function build(queues: unknown[]) {
    TestBed.configureTestingModule({
      providers: [
        { provide: QueueService, useValue: { getQueues: () => of(queues) } },
        { provide: TopicService, useValue: { getTopics: () => of([]), getSubscriptions: () => of([]) } },
        { provide: LoggerService, useValue: { log: () => undefined, error: () => undefined } },
        { provide: DeadLetterNotificationService, useValue: { updateFromSubscriptions: () => undefined } }
      ]
    });
    let nodes: any[] = [];
    TestBed.inject(TreeDataBuilderService).buildTree().subscribe(tree => (nodes = tree.find(c => c.id === 'category-queues')?.children ?? []));
    return nodes.map(n => [n.name, n.data.patternDisplay]);
  }

  it('a stream queue is Stream, a queue with two or more consumers is a Work queue with their count, and any other queue has no label', () => {
    expect(build([
      { name: 'events.stream', queueType: 'stream', consumerCount: 3 },
      { name: 'tasks', queueType: 'classic', consumerCount: 3 },
      { name: 'single', queueType: 'quorum', consumerCount: 1 },
      { name: 'idle', queueType: 'classic', consumerCount: 0 },
      { name: 'azure-queue' }
    ])).toStrictEqual([['events.stream', 'Stream'], ['tasks', 'Work queue, 3 consumers'], ['single', undefined], ['idle', undefined], ['azure-queue', undefined]]);
  });
});

describe('TreeDataBuilderService shows the queues and topics before the subscriptions are read', () => {
  function builderWith(topics: number, subscriptions: (topic: string) => Subject<unknown[]>) {
    const names = Array.from({ length: topics }, (_, i) => `topic-${String(i).padStart(3, '0')}`);
    const getSubscriptions = vi.fn((topic: string) => subscriptions(topic));
    const updated = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        { provide: QueueService, useValue: { getQueues: () => of([{ name: 'orders' }]) } },
        { provide: TopicService, useValue: { getTopics: () => of(names.map(name => ({ name, subscriptionCount: 1 }))), getSubscriptions } },
        { provide: LoggerService, useValue: { log: () => undefined, error: () => undefined } },
        { provide: DeadLetterNotificationService, useValue: { updateFromSubscriptions: updated } }
      ]
    });
    return { builder: TestBed.inject(TreeDataBuilderService), getSubscriptions, updated };
  }
  const topicsOf = (tree: any[]) => tree.find(c => c.id === 'category-topics')?.children ?? [];

  it('the tree is given at once with the queues and the topics, and again with the subscriptions when they are read', () => {
    const pending = new Map<string, Subject<unknown[]>>();
    const { builder, updated } = builderWith(2, topic => { const s = new Subject<unknown[]>(); pending.set(topic, s); return s; });
    const trees: any[][] = [];
    let done = false;
    const readingWhenGiven: boolean[] = [];
    builder.buildTree().subscribe({ next: tree => { trees.push(tree); readingWhenGiven.push(builder.readingSubscriptions()); }, complete: () => done = true });

    expect(trees.length, 'a first tree arrives while the subscriptions are still being read').toBe(1);
    expect(topicsOf(trees[0]).map((t: any) => [t.name, t.children?.length ?? 0])).toStrictEqual([['topic-000', 0], ['topic-001', 0]]);
    expect(builder.readingSubscriptions(), 'the builder says it is still reading').toBe(true);
    expect(builder.wholeCounts(), 'a tree without its subscriptions is not counted as whole').toBeNull();
    expect(updated, 'the dead-letter alerts are not rebuilt from a tree without subscriptions').not.toHaveBeenCalled();

    for (const [topic, subject] of pending) { subject.next([{ name: `sub-of-${topic}` }]); subject.complete(); }

    expect(trees.length, 'then the whole tree').toBe(2);
    expect(readingWhenGiven, 'the whole tree is given as no longer being read').toStrictEqual([true, false]);
    expect(topicsOf(trees[1]).map((t: any) => t.children.map((c: any) => c.name))).toStrictEqual([['sub-of-topic-000'], ['sub-of-topic-001']]);
    expect(done).toBe(true);
    expect(builder.readingSubscriptions()).toBe(false);
    expect(builder.wholeCounts()).toStrictEqual({ queues: 1, topics: 2, subscriptions: 2 });
    expect(updated).toHaveBeenCalledTimes(1);
    expect(updated.mock.calls[0][1], 'the queues go to the bell with the subscriptions').toStrictEqual([{ name: 'orders' }]);
  });

  it('at most 6 topics are asked for their subscriptions at the same time, however many there are', () => {
    const pending: Subject<unknown[]>[] = [];
    const { builder, getSubscriptions } = builderWith(40, () => { const s = new Subject<unknown[]>(); pending.push(s); return s; });
    builder.buildTree().subscribe();

    expect(getSubscriptions, '40 topics do not start 40 requests').toHaveBeenCalledTimes(6);
    pending[0].next([]); pending[0].complete();
    expect(getSubscriptions, 'one that answered lets the next one start').toHaveBeenCalledTimes(7);
  });

  it('a connection with no topic that has subscriptions gives one tree and reads nothing more', () => {
    const { builder, getSubscriptions } = builderWith(0, () => new Subject<unknown[]>());
    const trees: any[][] = [];
    builder.buildTree().subscribe(tree => trees.push(tree));
    expect(trees.length).toBe(1);
    expect(getSubscriptions).not.toHaveBeenCalled();
    expect(builder.readingSubscriptions()).toBe(false);
  });
});

describe('TreeDataBuilderService builds the tree of one open connection among several', () => {
  function builder() {
    const updated = vi.fn();
    const service = (name: string) => ({
      getQueues: vi.fn(() => of([{ name: `${name}-queue` }])),
      getTopics: vi.fn(() => of([{ name: 'events', subscriptionCount: 1 }])),
      getSubscriptions: vi.fn(() => of([{ name: `${name}-audit`, deadLetterMessageCount: 2 }]))
    });
    const active = service('active');
    const named: Record<string, ReturnType<typeof service>> = {};
    const on = vi.fn((id: string) => (named[id] ??= service(id)));
    TestBed.configureTestingModule({
      providers: [
        { provide: QueueService, useValue: { ...active, on } },
        { provide: TopicService, useValue: { ...active, on } },
        { provide: LoggerService, useValue: { log: () => undefined, error: () => undefined } },
        { provide: DeadLetterNotificationService, useValue: { updateFromSubscriptions: updated } }
      ]
    });
    return { builder: TestBed.inject(TreeDataBuilderService), active, named, updated };
  }
  const names = (tree: any[]) => tree.flatMap(c => (c.children ?? []).flatMap((n: any) => [n.name, ...(n.children ?? []).map((s: any) => s.name)]));
  const everyNode = (tree: any[]) => tree.flatMap(c => [c, ...(c.children ?? []), ...(c.children ?? []).flatMap((n: any) => n.children ?? [])]);

  it('every read names that connection, every node carries it, and nothing is read from the connection the app works on', () => {
    const { builder: service, active, named } = builder();
    let tree: any[] = [];

    service.buildTree('c-dev', () => false).subscribe(t => tree = t);

    expect(names(tree)).toStrictEqual(['c-dev-queue', 'events', 'c-dev-audit']);
    expect(everyNode(tree).map(n => n.connectionId)).toStrictEqual(['c-dev', 'c-dev', 'c-dev', 'c-dev', 'c-dev']);
    expect(named['c-dev'].getQueues).toHaveBeenCalledTimes(1);
    for (const read of [active.getQueues, active.getTopics, active.getSubscriptions]) expect(read).not.toHaveBeenCalled();
  });

  it('the subscriptions of a connection that is not the active one stay out of the bell, and those of the active one feed it', () => {
    const { builder: service, updated } = builder();

    service.buildTree('c-dev', () => false).subscribe();
    expect(updated).not.toHaveBeenCalled();

    service.buildTree('c-prod', () => true).subscribe();
    expect(updated).toHaveBeenCalledTimes(1);
  });

  it('a connection that stops being the active one while its subscriptions are read does not feed the bell with them', () => {
    const { builder: service, named, updated } = builder();
    service.buildTree('c-prod', () => true).subscribe();
    updated.mockClear();
    const pending = new Subject<unknown[]>();
    named['c-prod'].getSubscriptions.mockReturnValue(pending as never);
    let active = true;
    service.buildTree('c-prod', () => active).subscribe();

    active = false;
    pending.next([{ name: 'audit', deadLetterMessageCount: 9 }]);
    pending.complete();

    expect(updated, 'its alerts would be shown as those of the connection that is active now').not.toHaveBeenCalled();
  });

  it('the trees of two connections are kept apart: the names and the counts asked for one are its own', () => {
    const { builder: service } = builder();
    service.buildTree('c-dev', () => false).subscribe();
    service.buildTree('c-prod', () => true).subscribe();

    expect(service.loadedNames('c-dev').queues).toStrictEqual(['c-dev-queue']);
    expect(service.loadedNames('c-prod').queues).toStrictEqual(['c-prod-queue']);
    expect(service.wholeCounts('c-dev')).toStrictEqual({ queues: 1, topics: 1, subscriptions: 1 });
  });

  it('the subscriptions of a topic opened later are read from the connection of that topic and carry it', () => {
    const { builder: service, active, named } = builder();
    let tree: any[] = [];
    service.buildTree('c-dev', () => false).subscribe(t => tree = t);
    const topic = tree.find(c => c.id === 'category-topics').children[0];
    named['c-dev'].getSubscriptions.mockClear();
    let read: any[] = [];

    service.loadSubscriptions(topic).subscribe(s => read = s);

    expect(read.map(s => [s.name, s.connectionId])).toStrictEqual([['c-dev-audit', 'c-dev']]);
    expect(named['c-dev'].getSubscriptions).toHaveBeenCalledTimes(1);
    expect(active.getSubscriptions).not.toHaveBeenCalled();
  });

  it('what reads the counts of a connection follows the tree built for it later', () => {
    const { builder: service } = builder();
    const queues = computed(() => service.loadedCounts('c-dev').queues);
    expect(queues()).toBe(0);

    service.buildTree('c-dev', () => false).subscribe();

    expect(queues()).toBe(1);
  });

  it('one connection whose lists fail fails its own tree and leaves the tree of another as it was', () => {
    const { builder: service, named } = builder();
    service.buildTree('c-prod', () => true).subscribe();
    service.buildTree('c-dev', () => false).subscribe();
    named['c-dev'].getQueues.mockReturnValue(throwError(() => new Error('503')));
    let failed = false;

    service.buildTree('c-dev', () => false).subscribe({ error: () => failed = true });

    expect(failed).toBe(true);
    expect(service.wholeCounts('c-dev'), 'a failed build is not counted as whole').toBeNull();
    expect(service.wholeCounts('c-prod')).toStrictEqual({ queues: 1, topics: 1, subscriptions: 1 });
  });
});

describe('TreeDataBuilderService keeps the tree it read for a connection, for a screen that comes back to it', () => {
  function builder() {
    const subscriptions = { answer: (): unknown => of([{ name: 'audit' }]) };
    const service = (name: string) => ({
      getQueues: vi.fn(() => of([{ name: `${name}-queue` }])),
      getTopics: vi.fn(() => of([{ name: 'events', subscriptionCount: 1 }])),
      getSubscriptions: vi.fn(() => subscriptions.answer())
    });
    const active = service('active');
    const on = vi.fn((id: string) => service(id));
    TestBed.configureTestingModule({
      providers: [
        { provide: QueueService, useValue: { ...active, on } },
        { provide: TopicService, useValue: { ...active, on } },
        { provide: LoggerService, useValue: { log: () => undefined, error: () => undefined } },
        { provide: DeadLetterNotificationService, useValue: { updateFromSubscriptions: () => undefined } }
      ]
    });
    return { builder: TestBed.inject(TreeDataBuilderService), connections, subscriptions };
  }
  const queues = (tree: any[] | null) => tree?.find(c => c.id === 'category-queues')?.children.map((n: any) => n.name) ?? null;

  it('gives the whole tree read last for that connection, and nothing for a connection not read yet', () => {
    const { builder: service } = builder();
    expect(service.keptTree('c-dev'), 'nothing before a read').toBeNull();

    service.buildTree('c-dev', () => false).subscribe();

    expect(queues(service.keptTree('c-dev', false))).toStrictEqual(['c-dev-queue']);
    expect(service.keptTree('c-prod', false), 'the tree of one connection is never given for another').toBeNull();
  });

  it('the tree that names no connection is given only while the connection it was read from is the one the app works on', () => {
    const { builder: service, connections } = builder();
    service.buildTree().subscribe();
    expect(queues(service.keptTree(undefined, true))).toStrictEqual(['active-queue']);

    connections.currentConnectionId = 'c-dev';
    expect(service.keptTree(), 'read from c-prod, so not the tree of c-dev').toBeNull();
    connections.currentConnectionId = null;
    expect(service.keptTree(), 'a connection with no id is always read').toBeNull();
  });

  it('a tree still being read, or one that missed the subscriptions of a topic, is not given: the screen reads it', () => {
    const { builder: service, subscriptions } = builder();
    const pending = new Subject<unknown[]>();
    subscriptions.answer = () => pending;
    service.buildTree('c-dev', () => false).subscribe();
    expect(service.keptTree('c-dev', false), 'still reading the subscriptions').toBeNull();

    subscriptions.answer = () => throwError(() => new Error('503'));
    service.buildTree('c-dev', () => false).subscribe();
    expect(service.keptTree('c-dev', false), 'a topic could not be read').toBeNull();
  });

  it('for the connection the app works on, the kept tree is given only when it was the last to feed the bell: otherwise the bell and the counts are those of another broker', () => {
    const { builder: service } = builder();
    service.buildTree('c-dev', () => false).subscribe();
    service.buildTree('c-prod', () => true).subscribe();

    expect(queues(service.keptTree('c-dev', false)), 'not the active one: given').toStrictEqual(['c-dev-queue']);
    expect(service.keptTree('c-dev', true), 'c-dev became the active one while its tree had fed no bell: read again').toBeNull();
    expect(queues(service.keptTree('c-prod', true)), 'c-prod fed the bell last').toStrictEqual(['c-prod-queue']);

    service.buildTree('c-dev', () => true).subscribe();
    expect(service.keptTree('c-prod', true), 'the bell now holds c-dev').toBeNull();
    expect(queues(service.keptTree('c-dev', true))).toStrictEqual(['c-dev-queue']);
  });

  it('a connection that is closed loses its tree, so opening it again reads the broker', () => {
    const { builder: service, connections } = builder();
    service.buildTree('c-dev', () => false).subscribe();
    service.buildTree().subscribe();

    connections.open.set([{ connectionId: 'c-prod' }]);
    TestBed.tick();
    expect(service.keptTree('c-dev', false)).toBeNull();
    expect(queues(service.keptTree()), 'the one still open keeps its tree').toStrictEqual(['active-queue']);

    connections.open.set([]);
    TestBed.tick();
    connections.open.set([{ connectionId: 'c-prod' }]);
    TestBed.tick();
    expect(service.keptTree(), 'closed and opened again').toBeNull();
  });
});
