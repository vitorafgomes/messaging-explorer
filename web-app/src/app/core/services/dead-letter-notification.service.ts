import { Injectable, signal, computed, inject } from '@angular/core';
import { EntityCountsService } from './entity-counts.service';
import { QueueInfo } from '../models/queue.model';
import { SubscriptionInfo } from '../models/topic.model';

export interface DeadLetterAlert {
  /** The queue the alert is for; absent on an alert for a subscription, whose topic and name follow. */
  queueName?: string;
  topicName: string;
  subscriptionName: string;
  deadLetterMessageCount: number;
  /** The open connection the subscription is on, when it is not the one the app works on. */
  connectionId?: string;
  /** The name of that connection, as the bell says it. */
  connectionName?: string;
}

@Injectable({
  providedIn: 'root'
})
export class DeadLetterNotificationService {
  private readonly counts = inject(EntityCountsService);
  private readonly subscriptions = signal<DeadLetterAlert[]>([]);
  private readonly others = signal<DeadLetterAlert[]>([]);

  /**
   * The queues and the subscriptions that hold dead-letter messages, the largest first: the ones of the connection
   * the app works on, each with the latest count read for it anywhere in the app or the one it was listed with, and
   * the ones of the other open connections, as their last poll counted them.
   */
  readonly alerts = computed(() => [...this.subscriptions()
    .map(s => ({
      ...s,
      deadLetterMessageCount: this.counts.of(s.queueName ? EntityCountsService.key(s.queueName) : EntityCountsService.key(s.subscriptionName, s.topicName))?.deadLetterMessageCount ?? s.deadLetterMessageCount
    }))
    , ...this.others()]
    .filter(s => s.deadLetterMessageCount > 0)
    .sort((a, b) => b.deadLetterMessageCount - a.deadLetterMessageCount));
  readonly alertCount = computed(() => this.alerts().length);
  readonly hasAlerts = computed(() => this.alerts().length > 0);

  /** What the connection the app works on holds: its subscriptions and its queues, replacing what was said before. */
  updateFromSubscriptions(subscriptions: SubscriptionInfo[], queues: QueueInfo[] = []): void {
    this.subscriptions.set([
      ...queues.map(q => ({ queueName: q.name, topicName: '', subscriptionName: '', deadLetterMessageCount: q.deadLetterMessageCount })),
      ...subscriptions.map(s => ({ topicName: s.topicName, subscriptionName: s.name, deadLetterMessageCount: s.deadLetterMessageCount }))
    ]);
  }

  /** What the other open connections hold, replacing what was said of them before. */
  setOthers(alerts: DeadLetterAlert[]): void {
    this.others.set(alerts);
  }

  clear(): void {
    this.subscriptions.set([]);
  }
}
