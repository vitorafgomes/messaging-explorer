import { Component, LOCALE_ID, computed, inject, model, signal } from '@angular/core';
import { formatDate } from '@angular/common';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { EMPTY, Observable, catchError, exhaustMap, filter, switchMap, timer, finalize } from 'rxjs';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatIconModule } from '@angular/material/icon';
import { MatDialog } from '@angular/material/dialog';
import { ConfirmDialogComponent, ConfirmDialogData } from '../../shared/confirm-dialog.component';
import { LocalBroker, LocalBrokersService, LocalBrokersState } from './local-brokers.service';

/** The name of each broker on the screen and the line that says what it is. */
const BROKERS: Record<string, { name: string; what: string }> = {
  servicebus: { name: 'Azure Service Bus', what: 'The emulator Microsoft publishes, with the database it needs. It is an emulator: it reports no message counts and does not fail the way the real service does.' },
  rabbitmq: { name: 'RabbitMQ', what: 'A real RabbitMQ with its management screen. The app writes a password of its own for it and never uses the guest account.' },
};

/** Docker's own install page for each system the shell reports, and its general page when the app runs in a browser. */
const DOCKER_PAGES: Record<string, string> = {
  win32: 'https://docs.docker.com/desktop/setup/install/windows-install/',
  darwin: 'https://docs.docker.com/desktop/setup/install/mac-install/',
  linux: 'https://docs.docker.com/desktop/setup/install/linux/',
};
const DOCKER_PAGE = 'https://docs.docker.com/get-started/get-docker/';

/** The API's own sentence when it sent one, else a fixed one; never the text of an exception. */
export function sentence(error: { status?: number; error?: { message?: unknown } } | undefined): string {
  const message = error?.error?.message;
  if (typeof message === 'string' && message) return message;
  return error?.status ? `The local API answered ${error.status}.` : 'The local API of this app did not answer.';
}

/** One broker as the group draws it. */
export interface LocalBrokerRow {
  broker: LocalBroker;
  name: string;
  what: string;
  status: string;
  /** Whether the emulator's license is asked for in this row. */
  askLicense: boolean;
  /** Add, or Try again after an add that failed. */
  canAdd: boolean;
  addLocked: boolean;
  /** Start, or Try again after a start that failed; Remove beside it. */
  canStart: boolean;
  running: boolean;
  failed: boolean;
}

/**
 * The group "Local test brokers" of Settings: a RabbitMQ and an Azure Service Bus emulator that the API adds, starts,
 * stops and removes in Docker. It asks the API nothing while closed, and reads the state again every 2 seconds only
 * while a broker is adding or starting.
 */
@Component({
  selector: 'app-settings-local-brokers',
  standalone: true,
  imports: [RouterLink, MatButtonModule, MatCheckboxModule, MatIconModule],
  templateUrl: './settings-local-brokers.component.html',
  styleUrl: './settings-local-brokers.component.scss',
})
export class SettingsLocalBrokersComponent {
  private readonly service = inject(LocalBrokersService);
  private readonly dialog = inject(MatDialog);
  private readonly locale = inject(LOCALE_ID);

  /** Whether the group is open; it starts closed, and Settings keeps it open across launches when the user opened it. */
  readonly open = model(false);
  readonly state = signal<LocalBrokersState | null>(null);
  /** Whether the API answered 404: it lacks the feature, so the group is not shown. */
  readonly absent = signal(false);
  readonly loadError = signal('');
  /** The sentence of an operation that failed, by broker id. */
  readonly errors = signal<Record<string, string>>({});
  /** The brokers whose operation was sent and not answered yet; their buttons wait. */
  readonly sending = signal<Record<string, boolean>>({});
  /** Whether the user ticked the emulator's license in this visit. */
  readonly accepted = signal(false);

  private readonly shell = typeof window !== 'undefined' ? (window as any).electronAPI : undefined;
  readonly installDockerUrl = DOCKER_PAGES[this.shell?.platform] ?? DOCKER_PAGE;
  readonly licenseUrl = 'https://github.com/Azure/azure-service-bus-emulator-installer/blob/main/EMULATOR_EULA.txt';

  readonly busy = computed(() => (this.state()?.brokers ?? []).some(b => b.state === 'adding' || b.state === 'starting'));
  readonly rows = computed(() => (this.state()?.brokers ?? []).map(b => this.row(b)));

  /**
   * Reads the state each time the group opens, except when a failed read opened it, which shows that failure with
   * Retry; and reads it every 2 seconds while the group is open and a broker is adding or starting.
   */
  constructor() {
    toObservable(this.open).pipe(filter(open => open && !this.loadError()), takeUntilDestroyed()).subscribe(() => this.load());
    toObservable(computed(() => this.open() && this.busy())).pipe(
      switchMap(on => on ? timer(2000, 2000) : EMPTY),
      exhaustMap(() => this.service.load().pipe(catchError(() => EMPTY))),
      takeUntilDestroyed(),
    ).subscribe(state => this.apply(state));
  }

  /** Reads the state; a failure is shown in the group, which opens to show it. */
  load(): void {
    this.loadError.set('');
    this.service.load().subscribe({
      next: state => this.apply(state),
      error: error => {
        this.loadError.set(`The local test brokers could not be read. ${sentence(error)}`);
        this.open.set(true);
      },
    });
  }

  add(row: LocalBrokerRow): void {
    this.run(row.broker.id, this.service.add(row.broker.id, row.broker.needsLicense));
  }

  start(row: LocalBrokerRow): void {
    this.run(row.broker.id, this.service.start(row.broker.id));
  }

  stop(row: LocalBrokerRow): void {
    this.run(row.broker.id, this.service.stop(row.broker.id));
  }

  /** Removes the broker's containers and data, only after the user confirms it in the shared dialog. */
  remove(row: LocalBrokerRow): void {
    const data: ConfirmDialogData = {
      title: `Remove the local ${row.name}?`,
      message: `Its containers and its data are deleted. The connection "${row.broker.name}" and the downloaded images stay.`,
      confirmText: 'Remove',
      cancelText: 'Cancel',
      confirmColor: 'warn',
    };
    this.dialog.open(ConfirmDialogComponent, { width: '560px', data }).afterClosed().subscribe(confirmed => {
      if (confirmed === true) this.run(row.broker.id, this.service.remove(row.broker.id));
    });
  }

  /** Sends one operation for a broker; a second one for it waits until the first is answered. */
  private run(id: string, call: Observable<void>): void {
    if (this.sending()[id]) return;
    this.sending.update(sending => ({ ...sending, [id]: true }));
    this.errors.update(errors => ({ ...errors, [id]: '' }));
    call.pipe(finalize(() => this.sending.update(sending => ({ ...sending, [id]: false })))).subscribe({
      next: () => this.load(),
      error: error => this.errors.update(errors => ({ ...errors, [id]: sentence(error) })),
    });
  }

  /** Keeps the state; the sentence of a failed operation goes once its broker is read in another state. */
  private apply(state: LocalBrokersState | null): void {
    const before = new Map((this.state()?.brokers ?? []).map(b => [b.id, b.state]));
    const moved = (state?.brokers ?? []).filter(b => before.has(b.id) && before.get(b.id) !== b.state).map(b => b.id);
    if (moved.some(id => this.errors()[id])) this.errors.update(errors => Object.fromEntries(Object.entries(errors).filter(([id]) => !moved.includes(id))));
    this.absent.set(state === null);
    this.state.set(state);
  }

  private row(broker: LocalBroker): LocalBrokerRow {
    const known = BROKERS[broker.id] ?? { name: broker.name, what: '' };
    const failedAdd = broker.state === 'failed' && !broker.added;
    const notAdded = broker.state === 'notAdded' || failedAdd;
    const askLicense = broker.needsLicense && !broker.licenseAccepted && notAdded;
    const addLocked = askLicense && !this.accepted();
    const connection = `The connection "${broker.name}" is in Connections.`;
    const status = broker.state === 'adding' ? 'Adding: downloading the images and creating the containers. This can take a few minutes.'
      : broker.state === 'starting' ? 'Starting: waiting for the broker to answer.'
      : broker.state === 'running' ? (broker.since ? `Running since ${formatDate(broker.since, 'HH:mm', this.locale)}. ${connection}` : `Running. ${connection}`)
      : broker.state === 'stopped' ? `Added, stopped. ${connection}`
      : broker.state === 'failed' ? (failedAdd ? 'Not added.' : 'Added, stopped.')
      : addLocked ? 'Not added. Accept the license below to add it.' : 'Not added.';
    return {
      broker, status, askLicense, addLocked, name: known.name, what: known.what,
      canAdd: notAdded,
      canStart: broker.state === 'stopped' || (broker.state === 'failed' && !failedAdd),
      running: broker.state === 'running',
      failed: broker.state === 'failed',
    };
  }
}
