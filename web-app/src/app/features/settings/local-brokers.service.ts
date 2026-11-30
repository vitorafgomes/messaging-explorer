import { Injectable, inject } from '@angular/core';
import { Observable, catchError, of, throwError } from 'rxjs';
import { ApiService } from '../../core/services/api.service';
import { apiPath } from '../../core/services/api-path';

/** What the API last learnt of Docker: nothing until it ran a command, then whether Docker and compose answered. */
export type LocalDockerState = 'notAsked' | 'available' | 'notFound' | 'notRunning' | 'composeMissing';

/** The state of one local broker. */
export type LocalBrokerStateKind = 'notAdded' | 'adding' | 'stopped' | 'starting' | 'running' | 'failed';

/** One local test broker as the API reports it; it never carries the password of its connection. */
export interface LocalBroker {
  /** `servicebus` or `rabbitmq`. */
  id: string;
  name: string;
  state: LocalBrokerStateKind;
  /** True when its containers were created, whatever the state says. */
  added: boolean;
  /** Why it failed, one of a closed set; null unless failed. */
  failure: string | null;
  failurePort: number | null;
  /** The fixed sentence of the failure; null unless failed. */
  message: string | null;
  /** When the API first saw it run; null when it does not run, and after the API restarted until it reads it again. */
  since: string | null;
  connectionId: string;
  /** True for the Service Bus emulator, whose license the user accepts. */
  needsLicense: boolean;
  licenseAccepted: boolean;
}

/** The answer of `GET api/local-brokers`: Docker, then the Service Bus emulator and RabbitMQ. */
export interface LocalBrokersState {
  docker: LocalDockerState;
  brokers: LocalBroker[];
}

/**
 * The calls of the group "Local test brokers" of Settings, through `ApiService`. An add or a start answers 202 and
 * runs in the background, a stop or a remove answers 204: none of them answers the state, which is read again.
 */
@Injectable({ providedIn: 'root' })
export class LocalBrokersService {
  private readonly api = inject(ApiService);

  /** Reads the state; null when the API answers 404, which means it lacks the feature. Any other failure reaches the caller. */
  load(): Observable<LocalBrokersState | null> {
    return this.api.get<LocalBrokersState>('local-brokers').pipe(
      catchError((error: { status?: number }) => error?.status === 404 ? of(null) : throwError(() => error)));
  }

  /** Adds a broker; the emulator's license is accepted only when the user ticked it, and RabbitMQ is sent no body. */
  add(id: string, licenseAccepted: boolean): Observable<void> {
    return this.api.post<void>(apiPath`local-brokers/${id}`, licenseAccepted ? { licenseAccepted: true } : null);
  }

  start(id: string): Observable<void> {
    return this.api.post<void>(apiPath`local-brokers/${id}/start`, null);
  }

  stop(id: string): Observable<void> {
    return this.api.post<void>(apiPath`local-brokers/${id}/stop`, null);
  }

  /** Removes the broker's containers and data; the API keeps its connection and the downloaded images. */
  remove(id: string): Observable<void> {
    return this.api.delete<void>(apiPath`local-brokers/${id}`);
  }
}
