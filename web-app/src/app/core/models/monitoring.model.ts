export interface MonitoringSnapshot {
  timestamp: string;
  queues: MonitoringEntity[];
  subscriptions: MonitoringSubscription[];
  /** What the broker counted as processed; null when it does not count it, and absent from an older API. */
  processed?: MonitoringProcessed | null;
}

/** The deliveries the broker counted as acknowledged on every queue since it began counting, and how many per minute now. */
export interface MonitoringProcessed {
  acknowledged: number;
  perMinute: number;
}

/**
 * The answer of the snapshot route: the latest snapshot, null until the API has polled the broker once;
 * how often the API polls; and when its last poll failed, null once a later poll succeeded.
 */
export interface MonitoringStatus {
  snapshot: MonitoringSnapshot | null;
  pollIntervalSeconds: number;
  lastPollFailedAt: string | null;
}

/** The counts of one entity. A null count is one the broker does not count for this entity. */
export interface MonitoringEntity {
  name: string;
  activeMessageCount: number;
  deadLetterMessageCount: number;
  transferMessageCount: number;
  scheduledMessageCount: number | null;
  transferDeadLetterMessageCount: number | null;
}

export interface MonitoringSubscription extends MonitoringEntity {
  topicName: string;
}
