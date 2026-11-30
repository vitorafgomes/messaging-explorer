import { EntityType, TreeNode } from './tree-node.model';
import { QueueInfo } from './queue.model';
import { TopicInfo, SubscriptionInfo } from './topic.model';

export interface EntitySelection {
  type: EntityType;
  node: TreeNode;
  entity?: QueueInfo | TopicInfo | SubscriptionInfo;
  /** The open connection the entity belongs to: the one its node names, else the one active as it was selected; null when nothing is connected. */
  connectionId?: string | null;
}

export interface SelectionState {
  selection: EntitySelection | null;
  loading: boolean;
  error: string | null;
  /** The node being read while `loading` is true; the selection still holds the one shown before. */
  loadingNode?: TreeNode | null;
}
