import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { firstValueFrom, of, throwError } from 'rxjs';
import { ApiService } from '../../core/services';
import { HistoryService, HistoryState } from './history.service';

const STATE: HistoryState = { enabled: true, keepDays: 30, file: '/data/history.db', sizeBytes: 4096, oldestRecord: '2026-11-09T10:00:00Z', operations: 2, countReadings: 5 };

describe('HistoryService: the calls of the Monitoring history, through ApiService', () => {
  let api: { get: ReturnType<typeof vi.fn>; put: ReturnType<typeof vi.fn>; delete: ReturnType<typeof vi.fn> };
  let service: HistoryService;

  beforeEach(() => {
    api = { get: vi.fn(() => of(STATE)), put: vi.fn(() => of(STATE)), delete: vi.fn(() => of(undefined)) };
    TestBed.configureTestingModule({ providers: [{ provide: ApiService, useValue: api }] });
    service = TestBed.inject(HistoryService);
  });

  it('reads GET history, stores the setting with PUT history/settings and deletes with DELETE history', async () => {
    expect(await firstValueFrom(service.load())).toEqual(STATE);
    expect(await firstValueFrom(service.change(false, 7))).toEqual(STATE);
    await firstValueFrom(service.delete());

    expect(api.get.mock.calls).toStrictEqual([['history']]);
    expect(api.put.mock.calls).toStrictEqual([['history/settings', { enabled: false, keepDays: 7 }]]);
    expect(api.delete.mock.calls).toStrictEqual([['history']]);
  });

  it('answers null when the API answers 404, and passes any other failure on', async () => {
    api.get.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })));
    expect(await firstValueFrom(service.load())).toBeNull();

    api.get.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
    await expect(firstValueFrom(service.load())).rejects.toMatchObject({ status: 500 });
  });
});
