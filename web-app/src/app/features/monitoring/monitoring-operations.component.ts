import { ChangeDetectionStrategy, Component, LOCALE_ID, computed, effect, inject, input, signal } from '@angular/core';
import { formatDate, formatNumber } from '@angular/common';
import { MatTableModule } from '@angular/material/table';
import { MonitoringProcessed } from '../../core/models/monitoring.model';
import { HistoryHour, HistoryOperation, HistoryService, HistoryTotal } from '../settings/history.service';
import { sentence } from '../settings/settings-local-brokers.component';

/** One operation as the table draws it. */
interface OperationRow {
  key: string;
  when: string;
  operation: string;
  entity: string;
  messages: string;
  leftBehind: string;
  result: string;
}

const DAY_MS = 24 * 60 * 60 * 1000;

/**
 * The sections "Processed, last 24 hours" and "What this app did" of the Monitoring overview: what the broker counted
 * as acknowledged beside what this app resubmitted, deleted and moved, then each operation this app ran, newest first.
 * The record is read again each time the counts are read.
 */
@Component({
  selector: 'app-monitoring-operations',
  standalone: true,
  imports: [MatTableModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (!absent()) {
      <section class="table-section" aria-label="Processed">
        <h3>Processed, last 24 hours</h3>
        <div class="cards">
          <div class="card">
            <span class="card-label">Counted by the broker</span>
            @if (processed(); as counted) {
              <span class="card-value">{{ number(lastDay()) }}</span>
              <span class="card-note">acknowledged deliveries, {{ number(counted.perMinute, '1.0-1') }} per minute now</span>
              @if (countedHours() < hours().length) {
                <span class="card-note">Counted in {{ countedHours() }} of the last {{ hours().length }} hours.</span>
              }
            } @else {
              <span class="card-value unavailable">Not available from this broker</span>
            }
            <span class="card-note">RabbitMQ: management statistics. Azure Service Bus: Azure Monitor, or "Not available from this broker".</span>
          </div>
          <div class="card">
            <span class="card-label">Done by this app</span>
            <span class="card-value">{{ number(done().total) }}</span>
            <span class="card-note">resubmitted {{ number(done().resubmit) }}, deleted {{ number(done().delete) }}, moved {{ number(done().move) }}</span>
            <span class="card-note">This app's own record. {{ number(done().leftBehind) }} left behind.</span>
          </div>
        </div>
        @if (hoursError()) {
          <p class="inline-error" role="alert">{{ hoursError() }}</p>
        }
        @if (chart(); as chart) {
          <figure>
            <figcaption>
              <span class="caption">Per hour</span>
              <span class="legend"><span class="swatch broker" aria-hidden="true"></span>Counted by the broker</span>
              <span class="legend"><span class="swatch app" aria-hidden="true"></span>Done by this app</span>
            </figcaption>
            <svg role="img" [attr.aria-label]="chart.label" width="100%" height="120" viewBox="0 0 480 96" preserveAspectRatio="none">
              <path class="grid" d="M0 8H480M0 52H480M0 95.5H480" fill="none" stroke-width="1" vector-effect="non-scaling-stroke"></path>
              @for (bar of chart.bars; track bar.x) {
                <rect [attr.class]="bar.series" [attr.x]="bar.x" [attr.y]="96 - bar.height" width="8" [attr.height]="bar.height"></rect>
              }
            </svg>
            <div class="axis">
              @for (label of chart.axis; track label) {
                <span>{{ label }}</span>
              }
            </div>
          </figure>
        }
        <p class="note">A count is what waits now; it rises and falls with what arrives and what leaves, so it is never used to work out how many were processed. With the history off in Settings, Data, these numbers cover only this session.</p>
      </section>
      <section class="table-section" aria-label="What this app did">
        <h3>What this app did</h3>
        @if (error()) {
          <p class="inline-error" role="alert">{{ error() }}</p>
        }
        @if (rows().length > 0) {
          <table mat-table [dataSource]="rows()" [trackBy]="key" aria-label="What this app did">
            <ng-container matColumnDef="when"><th mat-header-cell *matHeaderCellDef>When</th><td mat-cell *matCellDef="let o">{{ o.when }}</td></ng-container>
            <ng-container matColumnDef="operation"><th mat-header-cell *matHeaderCellDef>Operation</th><td mat-cell *matCellDef="let o">{{ o.operation }}</td></ng-container>
            <ng-container matColumnDef="entity"><th mat-header-cell *matHeaderCellDef>Entity</th><td mat-cell *matCellDef="let o">{{ o.entity }}</td></ng-container>
            <ng-container matColumnDef="messages"><th mat-header-cell *matHeaderCellDef class="number">Messages</th><td mat-cell *matCellDef="let o" class="number">{{ o.messages }}</td></ng-container>
            <ng-container matColumnDef="leftBehind"><th mat-header-cell *matHeaderCellDef class="number">Left behind</th><td mat-cell *matCellDef="let o" class="number">{{ o.leftBehind }}</td></ng-container>
            <ng-container matColumnDef="result"><th mat-header-cell *matHeaderCellDef>Result</th><td mat-cell *matCellDef="let o">{{ o.result }}</td></ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr mat-row *matRowDef="let o; columns: columns"></tr>
          </table>
        } @else if (!error()) {
          <p class="empty">Nothing yet. A resubmit, delete, move, purge or send run from this app shows here.</p>
        }
        <p class="note">One row per operation. No message body, property or secret is recorded.</p>
      </section>
    }
  `,
  styles: `
    :host { display: flex; flex-direction: column; gap: 24px; min-width: 0; }
    .cards { display: flex; flex-wrap: wrap; gap: 12px; }
    .card { display: flex; flex-direction: column; gap: 2px; flex: 1 1 0; min-width: 220px; box-sizing: border-box; padding: 12px 16px; border-radius: 8px; background: var(--mat-sys-surface-container-low); }
    .card-label { font: var(--mat-sys-body-small); color: var(--mat-sys-on-surface-variant); }
    .card-value { font: var(--mat-sys-headline-medium); font-variant-numeric: tabular-nums; }
    .card-value.unavailable { font: var(--mat-sys-title-medium); }
    .card-note { font: var(--mat-sys-body-small); color: var(--mat-sys-on-surface-variant); }
    figure { display: flex; flex-direction: column; gap: 8px; box-sizing: border-box; margin: 0; padding: 12px 16px; border-radius: 8px; background: var(--mat-sys-surface-container-low); }
    figcaption { display: flex; flex-wrap: wrap; align-items: baseline; gap: 8px 16px; font: var(--mat-sys-body-small); color: var(--mat-sys-on-surface-variant); }
    .caption { flex: 1 1 160px; font: var(--mat-sys-title-small); color: var(--mat-sys-on-surface); }
    .legend { display: inline-flex; align-items: center; gap: 6px; }
    .swatch { width: 10px; height: 10px; border-radius: 2px; }
    .swatch.broker, rect.broker { background: var(--mat-sys-primary); fill: var(--mat-sys-primary); }
    .swatch.app, rect.app { background: var(--mat-sys-tertiary); fill: var(--mat-sys-tertiary); }
    .grid { stroke: var(--mat-sys-outline-variant); }
    .axis { display: flex; justify-content: space-between; font: var(--mat-sys-body-small); color: var(--mat-sys-on-surface-variant); font-variant-numeric: tabular-nums; }
    .table-section { display: flex; flex-direction: column; gap: 8px; min-width: 0; overflow-x: auto; }
    h3 { margin: 0; font: var(--mat-sys-title-medium); }
    p { margin: 0; }
    .number { text-align: right; font-variant-numeric: tabular-nums; }
    .note, .empty { color: var(--mat-sys-on-surface-variant); font: var(--mat-sys-body-small); }
    .inline-error { color: var(--mat-sys-error); }
  `,
})
export class MonitoringOperationsComponent {
  private readonly service = inject(HistoryService);
  private readonly locale = inject(LOCALE_ID);

  /** The time of the counts on screen; the operations are read again when it changes. */
  readonly at = input<string>();
  /** What the broker counted as processed, from the counts on screen; null or absent when it does not count it. */
  readonly processed = input<MonitoringProcessed | null>();

  readonly columns = ['when', 'operation', 'entity', 'messages', 'leftBehind', 'result'];
  readonly key = (_: number, row: OperationRow) => row.key;
  readonly operations = signal<HistoryOperation[]>([]);
  /** Whether the API answered 404: it lacks the feature, so the table is not shown. */
  readonly absent = signal(false);
  readonly error = signal('');
  readonly rows = computed(() => this.operations().map(operation => this.row(operation)));
  readonly totals = signal<HistoryTotal[]>([]);
  readonly hours = signal<HistoryHour[]>([]);
  readonly hoursError = signal('');
  /** What the broker acknowledged in the hours of the last 24 that have a count. */
  readonly lastDay = computed(() => this.hours().reduce((sum, hour) => sum + (hour.broker ?? 0), 0));
  /** How many of the hours read have a count from the broker. */
  readonly countedHours = computed(() => this.hours().filter(hour => hour.broker !== null).length);
  /** The bars of the last 24 hours, the hours named under them and the sentence that says the chart; null without the hours. */
  readonly chart = computed(() => {
    const hours = this.hours();
    if (hours.length === 0) return null;
    const max = Math.max(1, ...hours.map(hour => Math.max(hour.broker ?? 0, hour.app)));
    const bars = hours.flatMap((hour, i) => [
      { series: 'broker', x: i * 20 + 2, height: Math.round((hour.broker ?? 0) / max * 880) / 10 },
      { series: 'app', x: i * 20 + 10, height: Math.round(hour.app / max * 880) / 10 },
    ]).filter(bar => bar.height > 0);
    const clock = (hour: HistoryHour) => formatDate(hour.start, 'HH:mm', this.locale);
    const peak = (value: (hour: HistoryHour) => number) => hours.reduce((best, hour) => value(hour) > value(best) ? hour : best);
    const [broker, app] = [peak(hour => hour.broker ?? 0), peak(hour => hour.app)];
    const counted = (broker.broker ?? 0) > 0
      ? `the broker count peaks at ${this.number(broker.broker!)} around ${clock(broker)}`
      : hours.some(hour => hour.broker !== null) ? 'the broker counted nothing' : 'the broker gave no count';
    const done = app.app > 0
      ? `this app's operations ${(broker.broker ?? 0) > 0 ? '' : 'peak '}at ${this.number(app.app)} around ${clock(app)}`
      : 'this app ran no operation';
    const midnight = new Date();
    midnight.setHours(0, 0, 0, 0);
    const named = (hour: HistoryHour) => `${clock(hour)} ${new Date(hour.start).getTime() >= midnight.getTime() ? 'today' : 'yesterday'}`;
    return {
      bars,
      label: `Bars for each of the last 24 hours: ${counted} and ${done}`,
      axis: [named(hours[0]), clock(hours[Math.floor(hours.length / 2)]), named(hours[hours.length - 1])],
    };
  });
  /** What this app resubmitted, deleted and moved, and what all its operations left behind. */
  readonly done = computed(() => {
    const of = (kind: string) => this.totals().find(total => total.kind === kind)?.count ?? 0;
    const [resubmit, deleted, move] = [of('resubmit') + of('auto resubmit'), of('delete'), of('move')];
    return { resubmit, delete: deleted, move, total: resubmit + deleted + move, leftBehind: this.totals().reduce((sum, total) => sum + total.leftBehind, 0) };
  });

  constructor() {
    effect(() => {
      this.at();
      this.service.operations().subscribe({
        next: answer => {
          this.absent.set(answer === null);
          this.error.set('');
          this.operations.set(answer?.operations ?? []);
          this.totals.set(answer?.totals ?? []);
        },
        error: error => this.error.set(`Could not read what this app did. ${sentence(error)}`),
      });
      this.service.hours().subscribe({
        next: hours => { this.hoursError.set(''); this.hours.set(hours); },
        error: error => { this.hours.set([]); this.hoursError.set(`Could not read the last 24 hours. ${sentence(error)}`); },
      });
    });
  }

  number(value: number, digits?: string): string {
    return formatNumber(value, this.locale, digits);
  }

  private row(operation: HistoryOperation): OperationRow {
    return {
      key: `${operation.at}|${operation.connection}|${operation.kind}|${operation.entity}`,
      when: this.when(operation.at),
      operation: operation.kind.charAt(0).toUpperCase() + operation.kind.slice(1),
      entity: operation.entity,
      messages: operation.count === null ? 'Not counted' : formatNumber(operation.count, this.locale),
      leftBehind: formatNumber(operation.leftBehind, this.locale),
      result: this.result(operation),
    };
  }

  private when(at: string): string {
    const time = new Date(at);
    const midnight = new Date();
    midnight.setHours(0, 0, 0, 0);
    const clock = formatDate(time, 'HH:mm', this.locale);
    if (time.getTime() >= midnight.getTime()) return `Today ${clock}`;
    if (time.getTime() >= midnight.getTime() - DAY_MS) return `Yesterday ${clock}`;
    return `${formatDate(time, 'MMM d', this.locale)}, ${clock}`;
  }

  private result(operation: HistoryOperation): string {
    if (operation.leftBehind === 0 && operation.kind === 'purge') return 'Done, confirmed by typing the name';
    if (operation.leftBehind === 0) {
      return operation.durationMs >= 1000 ? `Done in ${formatNumber(Math.round(operation.durationMs / 1000), this.locale)} s` : 'Done';
    }
    const failed = operation.leftBehind - operation.possibleDuplicates;
    const duplicates = operation.possibleDuplicates;
    return [
      failed > 0 ? `${formatNumber(failed, this.locale)} failed` : '',
      duplicates > 0 ? `${formatNumber(duplicates, this.locale)} possible duplicate${duplicates === 1 ? '' : 's'}, not retried` : '',
    ].filter(Boolean).join(', ');
  }
}
