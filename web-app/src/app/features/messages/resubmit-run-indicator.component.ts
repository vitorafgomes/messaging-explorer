import { Component, computed, inject, input } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { catchError, forkJoin, map, of, switchMap } from 'rxjs';
import { DecimalPipe } from '@angular/common';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { ConnectionGroupService, ConnectionService, ResubmitRun, ResubmitRunService, formatDuration } from '../../core/services';
import type { ContinuousResubmitDialogData } from './continuous-resubmit-dialog.component';

const n = (value: number) => (value ?? 0).toLocaleString('en-US');

/** The percent of its count a run has read, 0 while the count is not known. */
export function runPercent(run: ResubmitRun): number {
  const { read, total } = run.progress();
  return total > 0 ? Math.min(100, Math.round((read * 100) / total)) : 0;
}

/** "resubmit running on orders, 480,000 of 700,000", or paused. */
export function runSummary(run: ResubmitRun): string {
  const p = run.progress();
  return `resubmit ${p.status === 'paused' ? 'paused' : 'running'} on ${run.target.entityName}, ${n(p.read)} of ${n(p.total)}`;
}

/**
 * The card of each automatic dead-letter resubmit that is running or paused, shown in the menu of
 * the Notifications bell; Open, Pause and Stop act through the run itself, as the dialog does.
 */
@Component({
  selector: 'app-resubmit-run-indicator',
  standalone: true,
  imports: [DecimalPipe, MatButtonModule, MatIconModule, MatProgressBarModule],
  template: `
    @for (run of runs.activeRuns(); track run) {
      @let p = run.progress();
      <div class="run-card">
        <strong>Resubmit {{ p.status === 'paused' ? 'paused' : 'running' }}: {{ p.read | number }} of {{ p.total | number }}</strong>
        <span class="where">Dead-letter of {{ run.target.entityName }}, back to the {{ run.target.topicName ? 'topic ' + run.target.topicName : 'queue' }}. {{ where(run) }}</span>
        <mat-progress-bar mode="determinate" [value]="percent(run)" [attr.aria-label]="'Read ' + p.read + ' of ' + p.total" />
        <span class="left">{{ leftLine(run) }}</span>
        <div class="actions">
          <button mat-button type="button" (click)="open(run)">Open</button>
          @if (p.status === 'paused') {
            <button mat-button type="button" (click)="run.resume()"><mat-icon aria-hidden="true">play_arrow</mat-icon>Resume</button>
          } @else {
            <button mat-button type="button" (click)="run.pause()"><mat-icon aria-hidden="true">pause</mat-icon>Pause</button>
          }
          <button mat-button type="button" (click)="run.stop()"><mat-icon aria-hidden="true">stop</mat-icon>Stop</button>
        </div>
      </div>
    }
  `,
  styles: [`
    .run-card { display: flex; flex-direction: column; gap: 8px; min-width: 300px; padding: 12px 16px; }
    .where, .left { font: var(--mat-sys-body-small); color: var(--mat-sys-on-surface-variant); }
    .actions { display: flex; justify-content: flex-end; gap: 4px; }
  `]
})
export class ResubmitRunIndicatorComponent {
  readonly runs = inject(ResubmitRunService);
  private readonly dialog = inject(MatDialog);

  private readonly connections = inject(ConnectionService);
  private readonly groups = inject(ConnectionGroupService);

  /** The environment of the active connection, for the runs on it. */
  readonly environment = input<string | null | undefined>();

  private readonly others = computed(() => [...new Set(this.runs.activeRuns().map(run => run.target.connectionId).filter(id => !!id && id !== this.connections.currentConnectionId))].sort().join('|'));

  /** The environment of each stored connection, read while a run is on a connection that is not the active one. */
  private readonly environments = toSignal(toObservable(this.others).pipe(switchMap(others => !others
    ? of(new Map<string, string | undefined>())
    : forkJoin([this.connections.getConnections(), this.groups.getGroups()]).pipe(
        map(([stored, groups]) => new Map(stored.map(c => [c.id, groups.find(g => g.id === c.environmentId)?.name]))),
        catchError(() => of(new Map<string, string | undefined>()))))), { initialValue: new Map<string, string | undefined>() });

  readonly percent = runPercent;

  /**
   * "Production, contoso.servicebus.windows.net.", or the connection alone with no environment. The environment is
   * the one of the run's own connection, never the active one's for a run on another.
   */
  where(run: ResubmitRun): string {
    const id = run.target.connectionId;
    const environment = id && id !== this.connections.currentConnectionId ? this.environments().get(id) : this.environment();
    return environment ? `${environment}, ${run.connection ?? 'an unnamed connection'}.` : `${run.connection ?? 'An unnamed connection'}.`;
  }

  /** "About 1 h 13 min left. 12 left behind, 3 of them possible duplicates." */
  leftLine(run: ResubmitRun): string {
    const p = run.progress();
    const left = (p.failed ?? 0) + (p.possibleDuplicates ?? 0);
    const time = p.remainingMs != null ? `About ${formatDuration(p.remainingMs)} left. ` : '';
    return time + (left === 0 ? 'Nothing left behind.' : `${n(left)} left behind, ${n(p.possibleDuplicates)} of them possible duplicates.`);
  }

  /** Opens the resubmit dialog of the run's entity, loaded on demand so the toolbar does not carry it. */
  async open(run: ResubmitRun): Promise<void> {
    const { ContinuousResubmitDialogComponent } = await import('./continuous-resubmit-dialog.component');
    const data: ContinuousResubmitDialogData = {
      entityType: run.target.entityType,
      entityName: run.target.entityName,
      topicName: run.target.topicName,
      connectionId: run.target.connectionId
    };
    this.dialog.open(ContinuousResubmitDialogComponent, { width: '720px', maxWidth: '95vw', data });
  }
}
