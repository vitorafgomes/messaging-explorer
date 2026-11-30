import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { switchMap } from 'rxjs/operators';
import { ApiCalls, ApiService, onConnection } from './api.service';
import { apiPath } from './api-path';
import {
  QueueInfo, MessageInfo, SendMessageRequest, BatchOperationResult, DeleteBatchRequest, ResubmitBatchRequest, MoveBatchRequest, QueueCreateOptions, QueueUpdate,
  CancelScheduledRequest, DeferredAction, DeferredBatchRequest, ActiveAction
} from '../models';

/**
 * Service for managing queues and their messages.
 * This service is provider-agnostic - the backend API handles the
 * abstraction between different messaging providers (Azure Service Bus, RabbitMQ).
 *
 * For Azure Service Bus, queues are native entities.
 * For RabbitMQ, queues are represented with their specific properties.
 */
@Injectable({
  providedIn: 'root'
})
export class QueueService {
  private readonly root = inject(ApiService);
  private readonly api: ApiCalls = this.root;

  /** The same calls, sent to one open connection instead of the active one. */
  on(connectionId: string): this {
    return onConnection(this, this.root, connectionId);
  }

  /**
   * Gets all queues from the current messaging provider.
   * @returns Observable array of queue information
   */
  getQueues(): Observable<QueueInfo[]> {
    return this.api.get<QueueInfo[]>('queues');
  }

  /**
   * Gets details for a specific queue.
   * @param name - The queue name
   * @returns Observable with queue information
   */
  getQueue(name: string): Observable<QueueInfo> {
    return this.api.get<QueueInfo>(apiPath`queues/${name}`);
  }

  /**
   * Creates a new queue.
   * @param name - The name for the new queue
   * @param options - Only the options the user set; omitted, the broker applies its defaults
   * @returns Observable that completes when the queue is created
   */
  createQueue(name: string, options?: QueueCreateOptions): Observable<void> {
    return this.api.post<void>('queues', options ? { name, options } : { name });
  }

  /**
   * Changes the given properties of a queue; a property not in `changes` is left as it is.
   * @returns Observable with the queue as the API reads it after the change
   */
  updateQueue(name: string, changes: QueueUpdate): Observable<QueueInfo> {
    return this.api.patch<QueueInfo>(apiPath`queues/${name}`, changes);
  }

  /**
   * Deletes a queue.
   * @param name - The name of the queue to delete
   * @returns Observable that completes when the queue is deleted
   */
  deleteQueue(name: string): Observable<void> {
    return this.api.delete<void>(apiPath`queues/${name}`);
  }

  /**
   * Peeks messages from a queue without removing them.
   * @param queueName - The queue name
   * @param count - Maximum number of messages to peek (default: 10)
   * @param fromSequenceNumber - First sequence number to read; absent reads from the head
   * @returns Observable array of messages
   */
  peekMessages(queueName: string, count: number = 10, fromSequenceNumber?: number): Observable<MessageInfo[]> {
    const from = fromSequenceNumber === undefined ? '' : apiPath`&fromSequenceNumber=${fromSequenceNumber}`;
    return this.api.get<MessageInfo[]>(apiPath`queues/${queueName}/messages?count=${count}` + from);
  }

  /**
   * Peeks dead letter messages from a queue.
   * For Azure Service Bus, this accesses the built-in dead letter queue.
   * For RabbitMQ, this accesses the configured dead letter exchange (DLX) queue.
   * @param queueName - The queue name
   * @param count - Maximum number of messages to peek (default: 10)
   * @param fromSequenceNumber - First sequence number to read; absent reads from the head
   * @param includeBody - False asks the API to leave the message bodies out
   * @returns Observable array of dead letter messages
   */
  peekDeadLetterMessages(queueName: string, count: number = 10, fromSequenceNumber?: number, includeBody = true): Observable<MessageInfo[]> {
    const from = fromSequenceNumber === undefined ? '' : apiPath`&fromSequenceNumber=${fromSequenceNumber}`;
    const body = includeBody ? '' : '&includeBody=false';
    return this.api.get<MessageInfo[]>(apiPath`queues/${queueName}/deadletter?count=${count}` + from + body);
  }

  /**
   * Sends a message to a queue.
   * @param queueName - The queue name
   * @param message - The message to send
   * @returns Observable with success status
   */
  sendMessage(queueName: string, message: SendMessageRequest): Observable<SendMessageResult> {
    return this.api.post<SendMessageResult>(apiPath`queues/${queueName}/messages`, message);
  }

  /**
   * Sends multiple messages to a queue in a batch.
   * @param queueName - The queue name
   * @param messages - Array of messages to send
   * @returns Observable with success status and count of sent messages
   */
  sendMessages(queueName: string, messages: SendMessageRequest[]): Observable<SendBatchResult> {
    return this.api.post<SendBatchResult>(apiPath`queues/${queueName}/messages/batch`, messages);
  }

  /**
   * Receives and removes messages from a queue.
   * @param queueName - The queue name
   * @param count - Maximum number of messages to receive (default: 10)
   * @returns Observable array of received messages
   */
  receiveMessages(queueName: string, count: number = 10): Observable<MessageInfo[]> {
    return this.api.post<MessageInfo[]>(apiPath`queues/${queueName}/messages/receive?count=${count}`, {});
  }

  /**
   * Resubmits a dead letter message back to the main queue.
   * Note: This operation requires sequence number support. Azure Service Bus supports this.
   * For providers that don't support sequence numbers (e.g., RabbitMQ), this may fail.
   * @param queueName - The queue name
   * @param sequenceNumber - The sequence number of the dead letter message
   * @returns Observable with success status
   */
  resubmitDeadLetterMessage(queueName: string, sequenceNumber: number, newMessageIdOnDuplicateDetection = false): Observable<{ success: boolean }> {
    const url = apiPath`queues/${queueName}/deadletter/${sequenceNumber}/resubmit`;
    return this.api.post<{ success: boolean }>(url, { newMessageIdOnDuplicateDetection });
  }

  /**
   * Resubmits multiple dead letter messages back to the main queue.
   * Note: This operation requires sequence number support. Azure Service Bus supports this.
   * For providers that don't support sequence numbers (e.g., RabbitMQ), this may fail.
   * @param queueName - The queue name
   * @param sequenceNumbers - Array of sequence numbers to resubmit
   * @returns Observable with batch operation result containing success/failure counts and details
   */
  resubmitDeadLetterMessages(queueName: string, sequenceNumbers: number[], newMessageIdOnDuplicateDetection = false, automatic = false): Observable<BatchOperationResult> {
    const request: ResubmitBatchRequest = { sequenceNumbers, newMessageIdOnDuplicateDetection, ...(automatic && { automatic }) };
    return this.api.post<BatchOperationResult>(apiPath`queues/${queueName}/deadletter/resubmit-batch`, request);
  }

  /**
   * Deletes multiple messages from a queue by sequence number.
   * @param queueName - The queue name
   * @param sequenceNumbers - Array of sequence numbers to delete
   * @param isDeadLetter - Whether to delete from dead letter queue (default: false)
   * @param all - When true, the backend drains the whole tab server-side and ignores sequenceNumbers (default: false)
   * @returns Observable with batch operation result containing success/failure counts and details
   */
  deleteMessages(queueName: string, sequenceNumbers: number[], isDeadLetter: boolean = false, all: boolean = false): Observable<BatchOperationResult> {
    const request: DeleteBatchRequest = { sequenceNumbers, all };
    const path = isDeadLetter ? 'deadletter' : 'messages';
    return this.api.post<BatchOperationResult>(apiPath`queues/${queueName}/${path}/delete-batch`, request);
  }

  /**
   * Moves multiple messages from a source queue to a target queue.
   * @param sourceQueueName - The source queue name
   * @param targetQueueName - The target queue name
   * @param sequenceNumbers - Array of sequence numbers to move
   * @param isDeadLetter - Whether to move from dead letter queue (default: false)
   * @returns Observable with batch operation result containing success/failure counts and details
   */
  moveMessages(sourceQueueName: string, targetQueueName: string, sequenceNumbers: number[], isDeadLetter: boolean = false, newMessageIdOnDuplicateDetection = false): Observable<BatchOperationResult> {
    const request: MoveBatchRequest = { sequenceNumbers, targetQueueName, newMessageIdOnDuplicateDetection };
    const path = isDeadLetter ? 'deadletter' : 'messages';
    return this.api.post<BatchOperationResult>(apiPath`queues/${sourceQueueName}/${path}/move-batch`, request);
  }

  /** Peeks the transfer dead-letter queue: messages this queue could not forward to another entity. */
  peekTransferDeadLetterMessages(queueName: string, count: number = 10, fromSequenceNumber?: number, includeBody = true): Observable<MessageInfo[]> {
    const from = fromSequenceNumber === undefined ? '' : apiPath`&fromSequenceNumber=${fromSequenceNumber}`;
    const body = includeBody ? '' : '&includeBody=false';
    return this.api.get<MessageInfo[]>(apiPath`queues/${queueName}/transferdeadletter?count=${count}` + from + body);
  }

  /** Deletes the given transfer dead-letter messages; never the whole queue, which has no purge. */
  deleteTransferDeadLetterMessages(queueName: string, sequenceNumbers: number[]): Observable<BatchOperationResult> {
    const request: DeleteBatchRequest = { sequenceNumbers, all: false };
    return this.api.post<BatchOperationResult>(apiPath`queues/${queueName}/transferdeadletter/delete-batch`, request);
  }

  /** Resubmits the given transfer dead-letter messages to the queue itself. */
  resubmitTransferDeadLetterMessages(queueName: string, sequenceNumbers: number[], newMessageIdOnDuplicateDetection = false, automatic = false): Observable<BatchOperationResult> {
    const request: ResubmitBatchRequest = { sequenceNumbers, newMessageIdOnDuplicateDetection, ...(automatic && { automatic }) };
    return this.api.post<BatchOperationResult>(apiPath`queues/${queueName}/transferdeadletter/resubmit-batch`, request);
  }

  /** Cancels scheduled messages: each is deleted before it is ever delivered. At most 500 per request. */
  cancelScheduledMessages(queueName: string, sequenceNumbers: number[]): Observable<BatchOperationResult> {
    const request: CancelScheduledRequest = { sequenceNumbers };
    return this.api.post<BatchOperationResult>(apiPath`queues/${queueName}/messages/cancel-scheduled`, request);
  }

  /** Dead-letters or defers active messages of a queue, each named by its sequence number; the API scans for them. */
  settleActiveMessages(queueName: string, action: ActiveAction, request: DeferredBatchRequest): Observable<BatchOperationResult> {
    return this.api.post<BatchOperationResult>(apiPath`queues/${queueName}/messages/${action}-batch`, request);
  }

  /** Deletes, resubmits or dead-letters deferred messages of a queue, each named by its sequence number. */
  settleDeferredMessages(queueName: string, action: DeferredAction, request: DeferredBatchRequest): Observable<BatchOperationResult> {
    return this.api.post<BatchOperationResult>(apiPath`queues/${queueName}/deferred/${action}-batch`, request);
  }

  /**
   * Purges messages from a queue.
   * @param queueName - The queue name
   * @param type - The type of messages to purge: 'active', 'deadletter', or 'all'
   * @returns Observable with success status
   */
  purgeMessages(queueName: string, type: string = 'active'): Observable<{ success: boolean }> {
    if (type === 'deadletter') {
      return this.api.delete<{ success: boolean }>(apiPath`queues/${queueName}/deadletter`);
    } else if (type === 'all') {
      // For 'all', we need to purge both active and dead-letter messages
      // We'll purge active first, then dead-letter
      return this.api.delete<{ success: boolean }>(apiPath`queues/${queueName}/messages`).pipe(
        switchMap(() => this.api.delete<{ success: boolean }>(apiPath`queues/${queueName}/deadletter`))
      );
    }
    // Default: purge only active messages
    return this.api.delete<{ success: boolean }>(apiPath`queues/${queueName}/messages`);
  }

  /**
   * Purges all dead letter messages from a queue.
   * @param queueName - The queue name
   * @returns Observable with success status
   */
  purgeDeadLetterMessages(queueName: string): Observable<{ success: boolean }> {
    return this.api.delete<{ success: boolean }>(apiPath`queues/${queueName}/deadletter`);
  }
}

/** What a single send answers: the sequence number the broker gave a scheduled message, null when sent at once. */
export interface SendMessageResult {
  success: boolean;
  sequenceNumber?: number | null;
}

/** What a batch send answers: how many were sent, and each message not sent by its position in the request. */
export interface SendBatchResult {
  success: boolean;
  count: number;
  failures?: { index: number; error: string }[];
}
