import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { TopicService } from './topic.service';
import { ApiService } from './api.service';
import { BatchOperationResult, SubscriptionRuleWrite } from '../models';

describe('TopicService', () => {
  let service: TopicService;
  let apiPost: ReturnType<typeof vi.fn>;
  let apiGet: ReturnType<typeof vi.fn>;
  let apiDelete: ReturnType<typeof vi.fn>;
  let apiPatch: ReturnType<typeof vi.fn>;
  let apiPut: ReturnType<typeof vi.fn>;

  const emptyResult: BatchOperationResult = {
    successCount: 0,
    failureCount: 0,
    failures: [],
    success: true
  };

  beforeEach(() => {
    apiPost = vi.fn().mockReturnValue(of(emptyResult));
    apiGet = vi.fn().mockReturnValue(of([]));
    apiDelete = vi.fn().mockReturnValue(of({ success: true }));
    apiPatch = vi.fn().mockReturnValue(of({}));
    apiPut = vi.fn().mockReturnValue(of({}));
    const apiServiceMock = { post: apiPost, get: apiGet, delete: apiDelete, patch: apiPatch, put: apiPut } as unknown as ApiService;

    TestBed.configureTestingModule({
      providers: [
        TopicService,
        { provide: ApiService, useValue: apiServiceMock }
      ]
    });
    service = TestBed.inject(TopicService);
  });

  it('a resubmit the automatic run asks for says so in its body, and one a person asks for carries no such member', () => {
    service.resubmitDeadLetterMessages('sales', 'eu', [1], false, true).subscribe();
    service.resubmitTransferDeadLetterMessages('sales', 'eu', [2], true, true).subscribe();
    service.resubmitDeadLetterMessages('sales', 'eu', [3]).subscribe();

    expect(apiPost.mock.calls).toEqual([
      ['topics/sales/subscriptions/eu/deadletter/resubmit-batch', { sequenceNumbers: [1], newMessageIdOnDuplicateDetection: false, automatic: true }],
      ['topics/sales/subscriptions/eu/transferdeadletter/resubmit-batch', { sequenceNumbers: [2], newMessageIdOnDuplicateDetection: true, automatic: true }],
      ['topics/sales/subscriptions/eu/deadletter/resubmit-batch', { sequenceNumbers: [3], newMessageIdOnDuplicateDetection: false }],
    ]);
  });

  describe('the transfer dead-letter queue of a subscription is reached through its own routes', () => {
    it('peek, delete and resubmit go to .../subscriptions/{name}/transferdeadletter with the dead-letter bodies, each name as one segment', () => {
      service.peekTransferDeadLetterMessages('sales/eu', 'a#1', 5).subscribe();
      service.deleteTransferDeadLetterMessages('sales/eu', 'a#1', [1, 2]).subscribe();
      service.resubmitTransferDeadLetterMessages('sales/eu', 'a#1', [3]).subscribe();

      const base = 'topics/sales%2Feu/subscriptions/a%231/transferdeadletter';
      expect(apiGet.mock.calls).toEqual([[`${base}?count=5`]]);
      expect(apiPost.mock.calls).toEqual([
        [`${base}/delete-batch`, { sequenceNumbers: [1, 2], all: false }],
        [`${base}/resubmit-batch`, { sequenceNumbers: [3], newMessageIdOnDuplicateDetection: false }]
      ]);
    });
  });

  describe('a dead-letter peek of a subscription reads from a position when one is given', () => {
    it('peeks the dead-letter and transfer dead-letter queues from the given sequence number, 0 included', () => {
      service.peekDeadLetterMessages('sales', 'eu', 500, 48211951).subscribe();
      service.peekDeadLetterMessages('sales', 'eu', 500, 0).subscribe();
      service.peekTransferDeadLetterMessages('sales', 'eu', 20, 7).subscribe();

      expect(apiGet.mock.calls.map(c => c[0])).toEqual([
        'topics/sales/subscriptions/eu/deadletter?count=500&fromSequenceNumber=48211951',
        'topics/sales/subscriptions/eu/deadletter?count=500&fromSequenceNumber=0',
        'topics/sales/subscriptions/eu/transferdeadletter?count=20&fromSequenceNumber=7'
      ]);
    });

    it('without a position the peek reads from the head with the URL it always had', () => {
      service.peekDeadLetterMessages('sales', 'eu', 5).subscribe();
      service.peekTransferDeadLetterMessages('sales', 'eu', 5).subscribe();

      expect(apiGet.mock.calls.map(c => c[0])).toEqual([
        'topics/sales/subscriptions/eu/deadletter?count=5',
        'topics/sales/subscriptions/eu/transferdeadletter?count=5'
      ]);
    });
  });

  describe('deleteMessages', () => {
    it('forwards the selected sequence numbers with all=false by default', () => {
      service.deleteMessages('sales', 'sub1', [1, 2, 3], true).subscribe();

      expect(apiPost).toHaveBeenCalledWith(
        'topics/sales/subscriptions/sub1/deadletter/delete-batch',
        { sequenceNumbers: [1, 2, 3], all: false }
      );
    });

    it('carries all=true and an empty sequence list when draining the whole tab', () => {
      service.deleteMessages('sales', 'sub1', [], true, true).subscribe();

      expect(apiPost).toHaveBeenCalledWith(
        'topics/sales/subscriptions/sub1/deadletter/delete-batch',
        { sequenceNumbers: [], all: true }
      );
    });
  });

  describe('cancel scheduled messages', () => {
    it('posts exactly the given sequence numbers to api/topics/{name}/messages/cancel-scheduled, the name as one segment', () => {
      service.cancelScheduledMessages('billing/events', [12, 13]).subscribe();

      expect(apiPost.mock.calls).toEqual([['topics/billing%2Fevents/messages/cancel-scheduled', { sequenceNumbers: [12, 13] }]]);
    });
  });

  describe('names in the URL', () => {
    it('sends the topic t/1 and the subscription s/2 as one segment each on every operation', () => {
      service.getTopic('t/1').subscribe();
      service.getSubscriptions('t/1').subscribe();
      service.getSubscription('t/1', 's/2').subscribe();
      service.peekMessages('t/1', 's/2', 5).subscribe();
      service.peekDeadLetterMessages('t/1', 's/2', 5).subscribe();
      service.deleteTopic('t/1').subscribe();
      service.deleteSubscription('t/1', 's/2').subscribe();
      service.purgeMessages('t/1', 's/2', 'all').subscribe();
      service.purgeDeadLetterMessages('t/1', 's/2').subscribe();
      service.sendMessage('t/1', { body: 'b' } as never).subscribe();
      service.sendMessages('t/1', []).subscribe();
      service.createSubscription('t/1', 's/2').subscribe();
      service.receiveMessages('t/1', 's/2', 6).subscribe();
      service.resubmitDeadLetterMessage('t/1', 's/2', 3).subscribe();
      service.resubmitDeadLetterMessages('t/1', 's/2', [2]).subscribe();
      service.deleteMessages('t/1', 's/2', [1], false).subscribe();

      expect(apiGet.mock.calls.map(c => c[0])).toEqual([
        'topics/t%2F1',
        'topics/t%2F1/subscriptions',
        'topics/t%2F1/subscriptions/s%2F2',
        'topics/t%2F1/subscriptions/s%2F2/messages?count=5',
        'topics/t%2F1/subscriptions/s%2F2/deadletter?count=5'
      ]);
      expect(apiDelete.mock.calls.map(c => c[0])).toEqual([
        'topics/t%2F1',
        'topics/t%2F1/subscriptions/s%2F2',
        'topics/t%2F1/subscriptions/s%2F2/messages',
        'topics/t%2F1/subscriptions/s%2F2/deadletter',
        'topics/t%2F1/subscriptions/s%2F2/deadletter'
      ]);
      expect(apiPost.mock.calls.map(c => c[0])).toEqual([
        'topics/t%2F1/messages',
        'topics/t%2F1/messages/batch',
        'topics/t%2F1/subscriptions',
        'topics/t%2F1/subscriptions/s%2F2/messages/receive?count=6',
        'topics/t%2F1/subscriptions/s%2F2/deadletter/3/resubmit',
        'topics/t%2F1/subscriptions/s%2F2/deadletter/resubmit-batch',
        'topics/t%2F1/subscriptions/s%2F2/messages/delete-batch'
      ]);
    });

    it('sends #, ?, % and a space inside a topic or subscription name as part of that one segment', () => {
      service.purgeMessages('orders#1', 'what?now').subscribe();
      service.deleteSubscription('50%off', 'my sub').subscribe();

      expect(apiDelete.mock.calls.map(c => c[0])).toEqual([
        'topics/orders%231/subscriptions/what%3Fnow/messages',
        'topics/50%25off/subscriptions/my%20sub'
      ]);
    });
  });

  describe('create and update a topic and a subscription', () => {
    it('create a topic with nothing set posts the name only to POST api/topics', () => {
      service.createTopic('events').subscribe();

      expect(apiPost.mock.calls[0][0]).toBe('topics');
      expect(apiPost.mock.calls[0][1]).toStrictEqual({ name: 'events' });
    });

    it('create a topic with options posts the name and exactly the options given', () => {
      service.createTopic('events', { supportOrdering: true }).subscribe();

      expect(apiPost.mock.calls[0][1]).toStrictEqual({ name: 'events', options: { supportOrdering: true } });
    });

    it('update a topic sends a PATCH to api/topics/{name} with the changes as the body', () => {
      service.updateTopic('t/1', { status: 'SendDisabled' }).subscribe();

      expect(apiPatch.mock.calls[0][0]).toBe('topics/t%2F1');
      expect(apiPatch.mock.calls[0][1]).toStrictEqual({ status: 'SendDisabled' });
    });

    it('create a subscription posts the name and options to POST api/topics/{topicName}/subscriptions', () => {
      service.createSubscription('t/1', 'audit', { maxDeliveryCount: 5 }).subscribe();
      service.createSubscription('t/1', 'plain').subscribe();

      expect(apiPost.mock.calls.map(c => c[0])).toEqual(['topics/t%2F1/subscriptions', 'topics/t%2F1/subscriptions']);
      expect(apiPost.mock.calls[0][1]).toStrictEqual({ name: 'audit', options: { maxDeliveryCount: 5 } });
      expect(apiPost.mock.calls[1][1]).toStrictEqual({ name: 'plain' });
    });

    it('update a subscription sends a PATCH to api/topics/{topicName}/subscriptions/{subscriptionName}', () => {
      service.updateSubscription('t/1', 's/2', { forwardDeadLetteredMessagesTo: '' }).subscribe();

      expect(apiPatch.mock.calls[0][0]).toBe('topics/t%2F1/subscriptions/s%2F2');
      expect(apiPatch.mock.calls[0][1]).toStrictEqual({ forwardDeadLetteredMessagesTo: '' });
    });
  });

  describe('list, add, replace and delete the rules of a subscription', () => {
    const sqlRule: SubscriptionRuleWrite = {
      name: 'physical-goods',
      filterType: 'Sql',
      sqlExpression: "category = 'physical' AND total > 0",
      correlation: null,
      sqlAction: "SET priority = 'normal'"
    };
    const correlationRule: SubscriptionRuleWrite = {
      name: 'uk-orders',
      filterType: 'Correlation',
      sqlExpression: null,
      correlation: {
        correlationId: null, messageId: null, to: null, replyTo: null, subject: 'order.created',
        sessionId: null, replyToSessionId: null, contentType: null,
        applicationProperties: [{ name: 'tenant', type: 'String', value: 'contoso-uk' }, { name: 'priority', type: 'Int64', value: '3' }]
      },
      sqlAction: null
    };

    it('the list is GET api/topics/{topic}/subscriptions/{subscription}/rules', () => {
      service.getRules('t/1', 's/2').subscribe();

      expect(apiGet.mock.calls).toStrictEqual([['topics/t%2F1/subscriptions/s%2F2/rules']]);
    });

    it('add posts the rule, exactly as given, to POST .../rules', () => {
      service.createRule('t/1', 's/2', correlationRule).subscribe();

      expect(apiPost.mock.calls).toStrictEqual([['topics/t%2F1/subscriptions/s%2F2/rules', correlationRule]]);
    });

    it('replace puts the whole rule to PUT .../rules/{ruleName}, the reserved $Default encoded as one segment', () => {
      service.replaceRule('t/1', 's/2', '$Default', { ...sqlRule, name: '$Default' }).subscribe();

      expect(apiPut.mock.calls).toStrictEqual([['topics/t%2F1/subscriptions/s%2F2/rules/%24Default', { ...sqlRule, name: '$Default' }]]);
    });

    it('delete is DELETE .../rules/{ruleName} with no body', () => {
      service.deleteRule('t/1', 's/2', 'physical-goods').subscribe();

      expect(apiDelete.mock.calls).toStrictEqual([['topics/t%2F1/subscriptions/s%2F2/rules/physical-goods']]);
    });
  });

  describe('a dead-letter peek of a subscription can leave the bodies out', () => {
    it('includeBody=false is sent only when the caller asks for no bodies, on both dead-letter queues', () => {
      service.peekDeadLetterMessages('sales', 'eu', 250, 10, false).subscribe();
      service.peekDeadLetterMessages('sales', 'eu', 250, 10, true).subscribe();
      service.peekTransferDeadLetterMessages('sales', 'eu', 250, 0, false).subscribe();

      expect(apiGet.mock.calls.map(c => c[0])).toEqual([
        'topics/sales/subscriptions/eu/deadletter?count=250&fromSequenceNumber=10&includeBody=false',
        'topics/sales/subscriptions/eu/deadletter?count=250&fromSequenceNumber=10',
        'topics/sales/subscriptions/eu/transferdeadletter?count=250&fromSequenceNumber=0&includeBody=false'
      ]);
    });
  });
});
