import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of, throwError } from 'rxjs';
import { ApiCalls, ApiService, onConnection } from '../../core/services/api.service';

/** The days a record of the Monitoring history can be kept for. */
export const HISTORY_PERIODS = [1, 7, 30, 90] as const;

/** The setting of the Monitoring history and what its file holds, as `GET api/history` answers. */
export interface HistoryState {
  enabled: boolean;
  keepDays: number;
  /** The full path of the file on this computer, whether or not it exists yet. */
  file: string;
  sizeBytes: number;
  /** When the oldest record was written; null while there is none. */
  oldestRecord: string | null;
  operations: number;
  countReadings: number;
}

/** One operation this app ran, as `GET api/history/operations` answers it: names and numbers, nothing of a message. */
export interface HistoryOperation {
  at: string;
  connection: string;
  /** `resubmit`, `delete`, `move`, `purge` or `send`. */
  kind: string;
  entity: string;
  /** How many messages; null when the broker did not say, as after a purge. */
  count: number | null;
  leftBehind: number;
  possibleDuplicates: number;
  durationMs: number;
}

/** What this app did, newest first, and whether it is kept on disk or only for this session. */
export interface HistoryOperations {
  enabled: boolean;
  operations: HistoryOperation[];
  /** What each kind of operation did in the last 24 hours, or in this session with the history off; absent from an older API. */
  totals?: HistoryTotal[];
}

/** One hour: what the broker acknowledged in it, null when it is not known, and what this app resubmitted, deleted and moved in it. */
export interface HistoryHour {
  start: string;
  broker: number | null;
  app: number;
}

/** How many messages the operations of one kind handled, and how many were left behind. */
export interface HistoryTotal {
  kind: string;
  count: number;
  leftBehind: number;
}

/** The calls of the Monitoring history, from Settings and from Monitoring, through `ApiService`. */
@Injectable({ providedIn: 'root' })
export class HistoryService {
  private readonly root = inject(ApiService);
  private readonly api: ApiCalls = this.root;

  /** The same calls, sent to one open connection instead of the active one. */
  on(connectionId: string): this {
    return onConnection(this, this.root, connectionId);
  }

  /** Reads the state; null when the API answers 404, which means it lacks the feature. Any other failure reaches the caller. */
  load(): Observable<HistoryState | null> {
    return this.api.get<HistoryState>('history').pipe(
      catchError((error: { status?: number }) => error?.status === 404 ? of(null) : throwError(() => error)));
  }

  /** Reads what this app did; null when the API answers 404, which means it lacks the feature. */
  operations(): Observable<HistoryOperations | null> {
    return this.api.get<HistoryOperations>('history/operations').pipe(
      catchError((error: { status?: number }) => error?.status === 404 ? of(null) : throwError(() => error)));
  }

  /** Reads the last 24 hours, oldest first; none when the API answers 404, which means it lacks the route. Any other failure reaches the caller. */
  hours(): Observable<HistoryHour[]> {
    return this.api.get<{ hours: HistoryHour[] }>('history/hours').pipe(
      map(answer => answer?.hours ?? []),
      catchError((error: { status?: number }) => error?.status === 404 ? of([]) : throwError(() => error)));
  }

  /** Stores the setting and answers the new state; turning it off deletes the history. */
  change(enabled: boolean, keepDays: number): Observable<HistoryState> {
    return this.api.put<HistoryState>('history/settings', { enabled, keepDays });
  }

  /** Deletes every record; the setting stays. */
  delete(): Observable<void> {
    return this.api.delete<void>('history');
  }
}
