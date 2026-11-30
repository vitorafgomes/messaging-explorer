import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { ApiService } from '../../core/services/api.service';
import { LocalBrokersService, LocalBrokersState } from './local-brokers.service';

const STATE: LocalBrokersState = { docker: 'notAsked', brokers: [] };

describe('LocalBrokersService: the local test brokers are read and changed through ApiService only', () => {
  let service: LocalBrokersService;
  let api: { get: ReturnType<typeof vi.fn>; post: ReturnType<typeof vi.fn>; delete: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    api = { get: vi.fn((): any => of(STATE)), post: vi.fn((): any => of(undefined)), delete: vi.fn((): any => of(undefined)) };
    TestBed.configureTestingModule({ providers: [{ provide: ApiService, useValue: api }] });
    service = TestBed.inject(LocalBrokersService);
  });

  it('reaches the five routes of the contract, with the license accepted only when the user ticked it and no body for RabbitMQ', () => {
    let read: LocalBrokersState | null = null;
    service.load().subscribe(state => read = state);
    service.add('servicebus', true).subscribe();
    service.add('rabbitmq', false).subscribe();
    service.start('rabbitmq').subscribe();
    service.stop('rabbitmq').subscribe();
    service.remove('servicebus').subscribe();

    expect(read, 'the state is answered as the API sent it').toBe(STATE);
    expect(api.get.mock.calls, 'GET api/local-brokers').toStrictEqual([['local-brokers']]);
    expect(api.post.mock.calls, 'add with the license for the emulator, add without a body for RabbitMQ, then start and stop').toStrictEqual([
      ['local-brokers/servicebus', { licenseAccepted: true }],
      ['local-brokers/rabbitmq', null],
      ['local-brokers/rabbitmq/start', null],
      ['local-brokers/rabbitmq/stop', null],
    ]);
    expect(api.delete.mock.calls, 'DELETE api/local-brokers/<id>').toStrictEqual([['local-brokers/servicebus']]);
  });

  it('a 404 on the state answers null, which means the API lacks the feature; any other failure reaches the caller', () => {
    api.get.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })));
    let absent: LocalBrokersState | null | undefined;
    service.load().subscribe(state => absent = state);
    expect(absent, 'an API without the feature answers null and no error').toBeNull();

    api.get.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
    let status = 0;
    service.load().subscribe({ error: (error: HttpErrorResponse) => status = error.status });
    expect(status, 'a 500 reaches the caller, which shows it').toBe(500);
  });
});
