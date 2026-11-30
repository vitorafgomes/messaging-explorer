import { Injectable, inject } from '@angular/core';
import { BehaviorSubject, Observable, of, Subject, Subscription } from 'rxjs';
import { map, skip } from 'rxjs/operators';
import { EntitySelection, SelectionState, EntityType, TreeNode, SubscriptionNodeData } from '../models';
import { QueueService } from './queue.service';
import { TopicService } from './topic.service';
import { LoggerService } from './logger.service';
import { ConnectionService } from './connection.service';
import { forConnection } from './for-connection';
import { QueueInfo } from '../models/queue.model';
import { TopicInfo, SubscriptionInfo } from '../models/topic.model';

@Injectable({
  providedIn: 'root'
})
export class EntitySelectionService {
  private readonly queueService = inject(QueueService);
  private readonly topicService = inject(TopicService);
  private readonly logger = inject(LoggerService);
  private readonly connections = inject(ConnectionService);

  private stateSubject = new BehaviorSubject<SelectionState>({
    selection: null,
    loading: false,
    error: null
  });

  private treeRefreshSubject = new Subject<void>();
  private pendingLoad?: Subscription;

  state$ = this.stateSubject.asObservable();
  selection$ = this.state$.pipe(map(state => state.selection));
  loading$ = this.state$.pipe(map(state => state.loading));
  error$ = this.state$.pipe(map(state => state.error));
  treeRefresh$ = this.treeRefreshSubject.asObservable();

  /**
   * Clears the selection on every connection status after the current one: a connect,
   * a disconnect or the startup status. An entity selected under one connection is
   * never acted on under another.
   */
  constructor() {
    this.connections.connectionStatus$
      .pipe(skip(1))
      .subscribe(() => this.clearSelection());
  }

  /**
   * Selects a node. The selection belongs to the connection the node names, else to the one active now, and the
   * entity is read from that connection.
   */
  select(node: TreeNode): void {
    this.pendingLoad?.unsubscribe();
    const connectionId = node.connectionId ?? this.connections.currentConnectionId ?? null;
    if (node.type === 'root' || node.type === 'category') {
      this.stateSubject.next({
        selection: { type: node.type, node, connectionId },
        loading: false,
        error: null
      });
      return;
    }

    this.stateSubject.next({
      ...this.stateSubject.value,
      loading: true,
      error: null,
      loadingNode: node
    });

    this.pendingLoad = this.loadEntityDetails(node, connectionId).subscribe({
      next: (entity) => {
        this.stateSubject.next({
          selection: { type: node.type, node, entity, connectionId },
          loading: false,
          error: null
        });
      },
      error: (err) => {
        this.stateSubject.next({
          selection: { type: node.type, node, connectionId },
          loading: false,
          error: err.message || 'Failed to load entity details'
        });
      }
    });
  }

  clearSelection(): void {
    this.pendingLoad?.unsubscribe();
    this.stateSubject.next({
      selection: null,
      loading: false,
      error: null
    });
  }

  refreshCurrentSelection(): void {
    const current = this.stateSubject.value.selection;
    if (current && current.node) {
      this.select({ ...current.node, connectionId: current.connectionId ?? current.node.connectionId });
    }
  }

  /** Shows the entity the API returned after a change to the current selection, without reading it again. */
  showEntity(entity: QueueInfo | TopicInfo | SubscriptionInfo): void {
    const current = this.stateSubject.value.selection;
    if (!current || !sameEntity(current.entity, entity)) return;
    this.pendingLoad?.unsubscribe();
    this.stateSubject.next({ selection: { ...current, entity }, loading: false, error: null });
  }

  refreshTree(): void {
    this.treeRefreshSubject.next();
  }

  private loadEntityDetails(node: TreeNode, connectionId: string | null): Observable<QueueInfo | TopicInfo | SubscriptionInfo | undefined> {
    const queues = forConnection(this.queueService, connectionId);
    const topics = forConnection(this.topicService, connectionId);
    switch (node.type) {
      case 'queue':
        return queues.getQueue(node.name);
      case 'topic':
        return topics.getTopic(node.name);
      case 'subscription':
        const subscriptionData = node.data as SubscriptionNodeData | undefined;
        const topicName = node.parent?.name || subscriptionData?.topicName;
        this.logger.log('Loading subscription details:', { nodeName: node.name, topicName, nodeData: node.data, parent: node.parent?.name });
        if (topicName) {
          return topics.getSubscription(topicName, node.name);
        }
        return of(undefined);
      default:
        return of(undefined);
    }
  }

  get currentSelection(): EntitySelection | null {
    return this.stateSubject.value.selection;
  }

  get isLoading(): boolean {
    return this.stateSubject.value.loading;
  }

  /** Selects a queue by its name, on the connection given or the active one. */
  navigateToQueue(queueName: string, connectionId?: string): void {
    this.select({ id: `queue-${queueName}`, name: queueName, type: 'queue', icon: 'inbox', expandable: false, level: 1, connectionId });
  }

  navigateToSubscription(topicName: string, subscriptionName: string, connectionId?: string): void {
    const node: TreeNode = {
      id: `${topicName}/subscriptions/${subscriptionName}`,
      name: subscriptionName,
      type: 'subscription',
      icon: 'mail',
      expandable: false,
      level: 2,
      data: { topicName } as SubscriptionNodeData,
      connectionId,
    };
    this.select(node);
  }
}

/** Whether two reads name the same queue, topic or subscription: the same name and, for a subscription, the same topic. */
function sameEntity(shown: unknown, changed: QueueInfo | TopicInfo | SubscriptionInfo): boolean {
  const a = shown as { name?: string; topicName?: string } | undefined;
  const b = changed as { name: string; topicName?: string };
  return !!a && a.name === b.name && a.topicName === b.topicName;
}
