import { Injectable, effect, inject, signal, untracked } from '@angular/core';
import { Observable, concat, forkJoin, from, of } from 'rxjs';
import { map, catchError, finalize, mergeMap, switchMap, toArray } from 'rxjs/operators';
import { TreeNode, QueueNodeData, TopicNodeData, SubscriptionNodeData } from '../models';
import { QueueService } from './queue.service';
import { TopicService } from './topic.service';
import { LoggerService } from './logger.service';
import { DeadLetterNotificationService } from './dead-letter-notification.service';
import { forConnection } from './for-connection';
import { ConnectionService } from './connection.service';
import { QueueInfo } from '../models/queue.model';
import { TopicInfo, SubscriptionInfo, MessagingPattern, getDetectedPattern, getPatternDisplay, toMessagingPattern } from '../models/topic.model';

/** A stream queue is a Stream; a queue two or more consumers compete for is a work queue; any other has no label. */
function queuePattern(queue: QueueInfo): string | undefined {
  if (queue.queueType === 'stream') return 'Stream';
  return (queue.consumerCount ?? 0) >= 2 ? `Work queue, ${queue.consumerCount} consumers` : undefined;
}

/** How many topics are asked for their subscriptions at the same time while the tree is built. */
const SUBSCRIPTION_READS = 6;

@Injectable({
  providedIn: 'root'
})
export class TreeDataBuilderService {
  private readonly queueService = inject(QueueService);
  private readonly topicService = inject(TopicService);
  private readonly logger = inject(LoggerService);
  private readonly notificationService = inject(DeadLetterNotificationService);
  private readonly connections = inject(ConnectionService);
  /**
   * The tree built last for each connection, whether that build succeeded and read the subscriptions of every topic,
   * and the connection it was read from; '' is the build that named no connection.
   */
  private readonly last = new Map<string, { tree: TreeNode[]; whole: boolean; of: string | null }>();
  /** The connection whose tree fed the bell last. */
  private bellOf: string | null = null;
  /** Counts the builds kept, so a template that reads the names or the counts follows them. */
  private readonly kept = signal(0);

  private keepBuild(key: string, tree: TreeNode[], whole: boolean, of: string | null): void {
    this.last.set(key, { tree, whole, of });
    this.kept.update(count => count + 1);
  }

  constructor() {
    effect(() => {
      const open = new Set((this.connections.open?.() ?? []).map(connection => connection.connectionId));
      for (const [key, build] of this.last) {
        if (build.of && !open.has(build.of) && this.last.delete(key)) untracked(() => this.kept.update(count => count + 1));
      }
    });
  }

  /**
   * The whole tree read last for a connection, or for the one the app works on when none is named, so a screen that
   * comes back to it shows it without reading the broker again. Null when none was read, when the last read failed,
   * missed the subscriptions of a topic or has not ended, and when the connection was closed since. For the
   * connection the app works on it is also null unless that connection was the last to feed the bell: the bell and
   * the counts kept by name would be those of another broker.
   */
  keptTree(connectionId?: string | null, active = true): TreeNode[] | null {
    const build = this.last.get(connectionId ?? '');
    const of = connectionId ?? this.connections.currentConnectionId;
    if (!build?.whole || !of || build.of !== of) return null;
    return active && this.bellOf !== of ? null : build.tree;
  }
  /** The connections whose latest build has given its queues and topics and is still reading the subscriptions. */
  private readonly reading = signal<ReadonlySet<string>>(new Set());

  /** Whether the latest build that named no connection is still reading the subscriptions. */
  readonly readingSubscriptions = () => this.isReading();

  /** Whether the latest build of a connection, or the one that named none, is still reading the subscriptions. */
  isReading(connectionId?: string | null): boolean {
    return this.reading().has(connectionId ?? '');
  }

  private setReading(key: string, reading: boolean): void {
    if (this.reading().has(key) === reading) return;
    const next = new Set(this.reading());
    if (reading) next.add(key); else next.delete(key);
    this.reading.set(next);
  }

  /** The build of a connection when a tree was built for it, else the build that named none. */
  private built(connectionId?: string | null): { tree: TreeNode[]; whole: boolean; of?: string | null } {
    this.kept();
    return (connectionId ? this.last.get(connectionId) : undefined) ?? this.last.get('') ?? { tree: [], whole: false };
  }

  /** Queue and topic names of the tree built last, for a connection when one is named. */
  loadedNames(connectionId?: string | null): { queues: string[]; topics: string[] } {
    const names = (id: string) => this.built(connectionId).tree.find(c => c.id === id)?.children?.map(n => n.name) ?? [];
    return { queues: names('category-queues'), topics: names('category-topics') };
  }

  /** How many queues, topics and subscriptions the tree built last holds, for a connection when one is named. */
  loadedCounts(connectionId?: string | null): { queues: number; topics: number; subscriptions: number } {
    const category = (id: string) => this.built(connectionId).tree.find(c => c.id === id)?.children ?? [];
    const topics = category('category-topics');
    return {
      queues: category('category-queues').length,
      topics: topics.length,
      subscriptions: topics.reduce((sum, topic) => sum + (topic.children?.length ?? 0), 0),
    };
  }

  /** The counts of the tree built last, or null when the latest build failed or missed a topic's subscriptions. */
  wholeCounts(connectionId?: string | null): { queues: number; topics: number; subscriptions: number } | null {
    return this.built(connectionId).whole ? this.loadedCounts(connectionId) : null;
  }

  /**
   * The tree of the connection. It is given at once with the queues and the topics, as soon as their two lists
   * answer, and again with the subscriptions under each topic once they are read: a connection with many topics
   * shows its entities while the subscriptions are still being read. The counts and the dead-letter alerts come
   * from the whole tree only.
   *
   * With `connectionId` it is the tree of that open connection: every read names it and every node carries it.
   * `feedsBell` is asked when the whole tree is read, not when the build starts: answering false keeps its
   * subscriptions out of the bell, as for a connection that is not, or is no longer, the active one.
   */
  buildTree(connectionId?: string | null, feedsBell: () => boolean = () => true): Observable<TreeNode[]> {
    const key = connectionId ?? '';
    const readFrom = connectionId ?? this.connections.currentConnectionId ?? null;
    const queueService = forConnection(this.queueService, connectionId);
    const topicService = forConnection(this.topicService, connectionId);
    const keep = (queues: QueueInfo[], topics: TopicInfo[], isWhole: boolean) => {
      const tree = this.createTreeStructure(queues, topics, connectionId);
      this.keepBuild(key, tree, isWhole, readFrom);
      return tree;
    };
    this.keepBuild(key, this.last.get(key)?.tree ?? [], false, readFrom);
    this.setReading(key, false);
    let whole = true;
    return forkJoin({
      queues: queueService.getQueues(),
      topics: topicService.getTopics()
    }).pipe(
      switchMap(({ queues, topics }) => {
        const withSubscriptions = topics.filter(t => t.subscriptionCount > 0);
        const finish = (all: TopicInfo[]) => {
          if (feedsBell()) {
            this.notificationService.updateFromSubscriptions(all.flatMap(t => t.subscriptions || []), queues);
            this.bellOf = readFrom;
          }
          this.setReading(key, false);
          return keep(queues, all, whole);
        };
        if (withSubscriptions.length === 0) return of(finish(topics));

        const first = keep(queues, topics, false);
        this.setReading(key, true);
        return concat(
          of(first),
          this.loadSubscriptionsForTopics(topicService, topics, withSubscriptions, () => whole = false).pipe(map(finish))
        );
      }),
      finalize(() => this.setReading(key, false))
    );
  }

  /** The topics with the subscriptions read for each, at most SUBSCRIPTION_READS at a time; one that fails is reported through missed and left empty. */
  private loadSubscriptionsForTopics(topicService: TopicService, topics: TopicInfo[], withSubscriptions: TopicInfo[], missed: () => void): Observable<TopicInfo[]> {
    return from(withSubscriptions).pipe(
      mergeMap(topic => topicService.getSubscriptions(topic.name).pipe(
        catchError(err => {
          this.logger.error(`[TreeDataBuilder] Error loading subscriptions for ${topic.name}:`, err);
          missed();
          return of([] as SubscriptionInfo[]);
        }),
        map(subscriptions => [topic.name, subscriptions] as const)
      ), SUBSCRIPTION_READS),
      toArray(),
      map(results => {
        const read = new Map(results);
        return topics.map(topic => ({ ...topic, subscriptions: read.get(topic.name) ?? [] }));
      })
    );
  }

  private createTreeStructure(queues: QueueInfo[], topics: TopicInfo[], connectionId?: string | null): TreeNode[] {
    const queuesCategory: TreeNode = {
      id: 'category-queues',
      name: 'Queues',
      type: 'category',
      icon: 'folder',
      expandable: queues.length > 0,
      level: 0,
      children: queues.map(q => this.createQueueNode(q))
    };

    const topicsCategory: TreeNode = {
      id: 'category-topics',
      name: 'Topics',
      type: 'category',
      icon: 'folder',
      expandable: topics.length > 0,
      level: 0,
      children: topics.map(t => this.createTopicNode(t))
    };

    // Set parent references
    queuesCategory.children?.forEach(child => child.parent = queuesCategory);
    topicsCategory.children?.forEach(child => child.parent = topicsCategory);

    if (connectionId) {
      for (const category of [queuesCategory, topicsCategory]) {
        for (const node of [category, ...(category.children ?? []), ...(category.children ?? []).flatMap(child => child.children ?? [])]) node.connectionId = connectionId;
      }
    }
    return [queuesCategory, topicsCategory];
  }

  private createQueueNode(queue: QueueInfo): TreeNode {
    const data: QueueNodeData = {
      activeMessageCount: queue.activeMessageCount,
      deadLetterMessageCount: queue.deadLetterMessageCount,
      sizeInBytes: queue.sizeInBytes,
      status: queue.status,
      forwardTo: queue.forwardTo,
      patternDisplay: queuePattern(queue)
    };

    return {
      id: `queue-${queue.name}`,
      name: queue.name,
      type: 'queue',
      icon: 'inbox',
      expandable: false,
      level: 1,
      data
    };
  }

  private createTopicNode(topic: TopicInfo): TreeNode {
    // Get detected pattern for RabbitMQ exchanges (with error handling)
    let detectedPattern = null;
    try {
      detectedPattern = getDetectedPattern(topic);
    } catch (err) {
      console.error(`[TreeDataBuilder] Error detecting pattern for ${topic.name}:`, err);
    }

    const data: TopicNodeData = {
      subscriptionCount: topic.subscriptionCount,
      sizeInBytes: topic.sizeInBytes,
      status: topic.status,
      detectedPattern: detectedPattern ? {
        pattern: detectedPattern.pattern,
        confidence: detectedPattern.confidence,
        reason: detectedPattern.reason
      } : undefined,
      patternDisplay: detectedPattern && toMessagingPattern(detectedPattern.pattern) !== MessagingPattern.None ? getPatternDisplay(detectedPattern.pattern) : undefined
    };

    const hasSubscriptions = topic.subscriptions && topic.subscriptions.length > 0;
    this.logger.log(`[TreeDataBuilder] Creating topic node: ${topic.name}, subscriptions: ${topic.subscriptions?.length || 0}, expandable: ${hasSubscriptions}, pattern: ${data.patternDisplay || 'none'}`);

    const topicNode: TreeNode = {
      id: `topic-${topic.name}`,
      name: topic.name,
      type: 'topic',
      icon: 'topic',
      expandable: hasSubscriptions,
      level: 1,
      data,
      children: topic.subscriptions?.map(s => this.createSubscriptionNode(s, topic.name)) || []
    };

    this.logger.log(`[TreeDataBuilder] Topic node created: ${topic.name}, expandable: ${topicNode.expandable}, children: ${topicNode.children?.length || 0}`);

    // Set parent references for subscriptions
    topicNode.children?.forEach(child => child.parent = topicNode);

    return topicNode;
  }

  private createSubscriptionNode(subscription: SubscriptionInfo, topicName: string): TreeNode {
    const data: SubscriptionNodeData = {
      topicName,
      activeMessageCount: subscription.activeMessageCount,
      deadLetterMessageCount: subscription.deadLetterMessageCount,
      status: subscription.status,
      routingKey: subscription.rules?.find(r => (r.filterType as string) === 'RoutingKey')?.sqlExpression ?? undefined
    };

    return {
      id: `subscription-${topicName}-${subscription.name}`,
      name: subscription.name,
      type: 'subscription',
      icon: 'subscriptions',
      expandable: false,
      level: 2,
      data
    };
  }

  /** Reads the subscriptions of one topic as tree nodes under it, for a topic whose list came without them. */
  loadSubscriptions(topic: TreeNode): Observable<TreeNode[]> {
    return forConnection(this.topicService, topic.connectionId).getSubscriptions(topic.name).pipe(
      map(subs => subs.map(s => ({ ...this.createSubscriptionNode(s, topic.name), parent: topic, connectionId: topic.connectionId })))
    );
  }

  refreshQueues(): Observable<TreeNode[]> {
    return this.queueService.getQueues().pipe(
      map(queues => queues.map(q => this.createQueueNode(q)))
    );
  }

  refreshTopics(): Observable<TreeNode[]> {
    return this.topicService.getTopics().pipe(
      map(topics => topics.map(t => this.createTopicNode(t)))
    );
  }
}
