import { ChangeDetectionStrategy, Component, LOCALE_ID, effect, inject, input, signal, untracked } from '@angular/core';
import { formatNumber } from '@angular/common';
import { MatButtonModule } from '@angular/material/button';
import { catchError, forkJoin, map, of } from 'rxjs';
import { ConnectionService, MonitoringService } from '../../core/services';

/** One open connection as its row says it. */
interface ConnectionRow {
  id: string;
  name: string;
  target: string;
  /** Its totals; a sentence in place of them while its poll has not answered or cannot be read. */
  active: string;
  deadLetter: string;
  entities: string;
  shown: boolean;
}

/**
 * The section "Connected brokers" of Monitoring, drawn while several connections are open: one row for each with what
 * waits and what is dead-lettered on it, from the last poll the API made of it. The row of the connection the screen
 * shows says so; Show on another makes it the one the screen shows, closing none.
 */
@Component({
  selector: 'app-monitoring-connections',
  standalone: true,
  imports: [MatButtonModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (error()) {
      <p class="error" role="alert">{{ error() }}</p>
    }
    @if (rows().length > 1) {
      <section class="table-section" aria-label="Connected brokers">
        <h3>Connected brokers ({{ rows().length }})</h3>
        <table>
          <thead>
            <tr><th scope="col">Connection</th><th scope="col" class="number">Active</th><th scope="col" class="number">Dead-letter</th><th scope="col" class="number">Entities</th><th scope="col"></th></tr>
          </thead>
          <tbody>
            @for (row of rows(); track row.id) {
              <tr [class.shown]="row.shown">
                <td><strong>{{ row.name }}</strong>&ngsp;<span class="target">{{ row.target }}</span></td>
                <td class="number">{{ row.active }}</td>
                <td class="number" [class.alert]="row.deadLetter !== '' && row.deadLetter !== '0'">{{ row.deadLetter }}</td>
                <td class="number">{{ row.entities }}</td>
                <td class="action">
                  @if (row.shown) {
                    <span class="here">Shown below</span>
                  } @else {
                    <button mat-button type="button" [attr.aria-label]="'Show ' + row.name" (click)="show(row)">Show</button>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
      </section>
    }
  `,
  styles: `
    :host { display: block; min-width: 0; }
    .table-section { display: flex; flex-direction: column; gap: 8px; overflow-x: auto; }
    h3 { margin: 0; font: var(--mat-sys-title-medium); }
    table { width: 100%; border-collapse: collapse; font-variant-numeric: tabular-nums; }
    th { padding: 8px 12px; border-bottom: 1px solid var(--mat-sys-outline); font: var(--mat-sys-label-medium); color: var(--mat-sys-on-surface-variant); text-align: left; }
    td { padding: 8px 12px; border-bottom: 1px solid var(--mat-sys-outline-variant); }
    .number { text-align: right; }
    .target, .here { color: var(--mat-sys-on-surface-variant); font: var(--mat-sys-body-small); }
    .error { margin: 0 0 8px; color: var(--mat-sys-error); font: var(--mat-sys-body-medium); }
    .alert { color: var(--mat-sys-error); font-weight: 500; }
    tr.shown { background: var(--mat-sys-surface-container-low); }
    .action { text-align: right; white-space: nowrap; }
  `,
})
export class MonitoringConnectionsComponent {
  private readonly connections = inject(ConnectionService);
  private readonly monitoring = inject(MonitoringService);
  private readonly locale = inject(LOCALE_ID);

  /** The time of the counts on screen; the rows are read again when it changes. */
  readonly at = input<string>();
  readonly rows = signal<ConnectionRow[]>([]);
  readonly error = signal('');

  constructor() {
    effect(() => {
      this.at();
      const open = this.connections.open().filter(o => !!o.connectionId);
      untracked(() => this.read(open.map(o => ({ id: o.connectionId!, target: o.target }))));
    });
  }

  /** Makes a connection the one the screen shows; one that is no longer open says so and the open ones are read again. */
  show(row: ConnectionRow): void {
    this.error.set('');
    this.connections.activate(row.id).subscribe({
      error: () => {
        this.error.set(`${row.name} is no longer connected.`);
        this.connections.refreshOpen();
      }
    });
  }

  private read(open: { id: string; target: string }[]): void {
    if (open.length < 2) {
      this.rows.set([]);
      return;
    }
    const number = (n: number) => formatNumber(n, this.locale);
    const names = this.connections.getConnections().pipe(map(all => new Map(all.map(c => [c.id, c.name]))), catchError(() => of(new Map<string, string>())));
    const totals = open.map(o => this.monitoring.on(o.id).getSnapshot().pipe(
      map(status => {
        const snapshot = status.snapshot;
        if (!snapshot) return { active: 'Waiting for its first poll', deadLetter: '', entities: '' };
        const all = [...(snapshot.queues ?? []), ...(snapshot.subscriptions ?? [])];
        return {
          active: number(all.reduce((sum, e) => sum + e.activeMessageCount, 0)),
          deadLetter: number(all.reduce((sum, e) => sum + e.deadLetterMessageCount, 0)),
          entities: number(all.length)
        };
      }),
      catchError(() => of({ active: 'Could not read its counts', deadLetter: '', entities: '' }))));
    forkJoin([names, forkJoin(totals)]).subscribe(([known, read]) => this.rows.set(open.map((o, i) => ({
      id: o.id, target: o.target, name: known.get(o.id) ?? o.target, shown: o.id === this.connections.currentConnectionId, ...read[i]
    }))));
  }
}
