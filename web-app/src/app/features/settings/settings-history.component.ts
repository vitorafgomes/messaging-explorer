import { ChangeDetectionStrategy, Component, LOCALE_ID, computed, inject, signal } from '@angular/core';
import { formatDate, formatNumber } from '@angular/common';
import { Observable, switchMap } from 'rxjs';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { ConfirmDialogComponent, ConfirmDialogData } from '../../shared/confirm-dialog.component';
import { HISTORY_PERIODS, HistoryService, HistoryState } from './history.service';
import { sentence } from './settings-local-brokers.component';

/** A size in the largest unit that keeps it at one or more: "512 bytes", "12 KB", "3.2 MB". */
function size(bytes: number, locale: string): string {
  if (bytes < 1024) return `${bytes} bytes`;
  if (bytes < 1024 * 1024) return `${formatNumber(bytes / 1024, locale, '1.0-0')} KB`;
  return `${formatNumber(bytes / (1024 * 1024), locale, '1.1-1')} MB`;
}

/**
 * The row "Monitoring history" of the Data group of Settings: whether the app keeps a history on this computer, for
 * how long, what its file holds, and its deletion. It is off until the user turns it on.
 */
@Component({
  selector: 'app-settings-history',
  standalone: true,
  imports: [MatButtonModule, MatButtonToggleModule, MatCheckboxModule],
  templateUrl: './settings-history.component.html',
  styleUrl: './settings-history.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SettingsHistoryComponent {
  private readonly service = inject(HistoryService);
  private readonly dialog = inject(MatDialog);
  private readonly locale = inject(LOCALE_ID);

  readonly periods = HISTORY_PERIODS.map(days => ({ days, label: days === 1 ? '1 day' : `${days} days` }));
  readonly state = signal<HistoryState | null>(null);
  /** Whether the API answered 404: it lacks the feature, so the row is not shown. */
  readonly absent = signal(false);
  readonly loadError = signal('');
  readonly error = signal('');
  /** Whether a change was sent and not answered yet; the controls wait. */
  readonly sending = signal(false);

  /** What the file holds, in one sentence. */
  readonly holds = computed(() => {
    const state = this.state();
    if (!state || state.operations + state.countReadings === 0) return 'No record yet.';
    const count = (n: number, word: string) => `${formatNumber(n, this.locale)} ${word}${n === 1 ? '' : 's'}`;
    const oldest = state.oldestRecord ? `, oldest record ${formatDate(state.oldestRecord, 'MMM d, y', this.locale)}` : '';
    return `${size(state.sizeBytes, this.locale)}${oldest}, ${count(state.operations, 'operation')} and ${count(state.countReadings, 'count reading')}.`;
  });

  constructor() {
    this.load();
  }

  /** Reads the setting and what the file holds. */
  load(): void {
    this.loadError.set('');
    this.service.load().subscribe({
      next: state => { this.state.set(state); this.absent.set(state === null); },
      error: error => this.loadError.set(`The Monitoring history setting could not be read. ${sentence(error)}`),
    });
  }

  /** Turns the history on, or off; turning it off while it holds records asks first, because it deletes them. */
  setEnabled(enabled: boolean): void {
    const state = this.state();
    if (!state) return;
    const records = state.operations + state.countReadings;
    if (enabled || records === 0) {
      this.send(this.service.change(enabled, state.keepDays), 'The setting was not changed.');
      return;
    }
    const data: ConfirmDialogData = {
      title: 'Turn the Monitoring history off?',
      message: `The history on this computer is deleted: ${formatNumber(records, this.locale)} record${records === 1 ? '' : 's'}. No broker is touched. It cannot be undone.`,
      confirmText: 'Turn off and delete',
      cancelText: 'Cancel',
      confirmColor: 'warn',
    };
    this.dialog.open(ConfirmDialogComponent, { width: '560px', data }).afterClosed().subscribe(confirmed => {
      if (confirmed === true) this.send(this.service.change(false, state.keepDays), 'The setting was not changed.');
    });
  }

  /** Changes how long a record is kept. */
  keep(days: number): void {
    const state = this.state();
    if (state && days !== state.keepDays) this.send(this.service.change(true, days), 'The period was not changed.');
  }

  /** Deletes every record, only after the user confirms it in the shared dialog; the setting stays on. */
  deleteNow(): void {
    const data: ConfirmDialogData = {
      title: 'Delete the Monitoring history?',
      message: 'Every record of the history on this computer is deleted. The setting stays on. No broker is touched. It cannot be undone.',
      confirmText: 'Delete history',
      cancelText: 'Cancel',
      confirmColor: 'warn',
    };
    this.dialog.open(ConfirmDialogComponent, { width: '560px', data }).afterClosed().subscribe(confirmed => {
      if (confirmed === true) {
        this.send(this.service.delete().pipe(switchMap(() => this.service.load() as Observable<HistoryState>)), 'The history was not deleted.');
      }
    });
  }

  private send(call: Observable<HistoryState>, failed: string): void {
    if (this.sending()) return;
    this.sending.set(true);
    this.error.set('');
    call.subscribe({
      next: state => { this.state.set(state); this.sending.set(false); },
      error: error => {
        this.error.set(`${failed} ${sentence(error)}`);
        this.sending.set(false);
      },
    });
  }
}
