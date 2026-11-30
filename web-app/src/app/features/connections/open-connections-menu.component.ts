import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ConnectionService } from '../../core/services';
import { ServiceBusConnection, getConnectionDisplayTarget } from '../../core/models/connection.model';
import { connectFailureSentence } from './connect-failure';

/**
 * The count the toolbar shows while several connections are open, as a button: it opens the list of the saved
 * connections, the connected ones checked. A click connects one that is not connected, leaving the others, or
 * disconnects one that is, and only that one. The saved connections are read each time the list opens.
 */
@Component({
  selector: 'app-open-connections-menu',
  standalone: true,
  imports: [RouterLink, MatIconModule, MatMenuModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button type="button" class="open-summary" title="Connect or disconnect" [matMenuTriggerFor]="menu" (menuOpened)="read()">{{ summary() }}</button>
    <mat-menu #menu="matMenu" class="open-connections-menu">
      @if (error()) {
        <p class="menu-error" role="alert">{{ error() }}</p>
      }
      @for (row of rows(); track row.connection.id) {
        <button mat-menu-item role="menuitemcheckbox" [attr.aria-checked]="row.open" (click)="toggle(row.connection, row.open)">
          <mat-icon aria-hidden="true">{{ row.open ? 'check_box' : 'check_box_outline_blank' }}</mat-icon>
          <span class="connection-name">{{ row.connection.name }}</span>
        </button>
      }
      <a mat-menu-item routerLink="/connections">Manage connections</a>
    </mat-menu>
  `,
  styles: `
    .open-summary {
      display: inline-flex; align-items: center; flex: none; height: 32px; padding: 0 12px; border: 1px solid var(--bar-separator);
      border-radius: 999px; background: transparent; color: var(--bar-fg); font: var(--mat-sys-label-large); white-space: nowrap; cursor: pointer;
    }
    .menu-error { margin: 0; padding: 8px 16px; color: var(--mat-sys-error); font: var(--mat-sys-body-medium); }
  `,
})
export class OpenConnectionsMenuComponent {
  private readonly connections = inject(ConnectionService);
  private readonly snackBar = inject(MatSnackBar);

  /** What the button says: how many are connected and how many are shown. */
  readonly summary = input.required<string>();
  private readonly stored = signal<ServiceBusConnection[]>([]);
  readonly error = signal('');
  readonly rows = computed(() => {
    const open = new Set(this.connections.open().map(o => o.connectionId));
    return this.stored().map(connection => ({ connection, open: open.has(connection.id) }));
  });

  /** Reads the saved connections for the list. */
  read(): void {
    this.connections.getConnections().subscribe({
      next: stored => { this.error.set(''); this.stored.set(stored); },
      error: () => { this.stored.set([]); this.error.set('Could not read the saved connections.'); }
    });
  }

  /** Disconnects a connected connection, or connects one that is not; the others stay as they are. */
  toggle(connection: ServiceBusConnection, open: boolean): void {
    if (open) {
      this.connections.disconnectOne(connection.id).subscribe({
        next: () => this.snackBar.open(`Disconnected from ${connection.name}`, 'Close', { duration: 3000 }),
        error: () => this.failed(`${connection.name} was not disconnected: the local API answered with an error.`)
      });
      return;
    }
    this.connections.connect(connection.id).subscribe({
      next: () => this.snackBar.open(`Connected to ${connection.name}`, 'Close', { duration: 3000 }),
      error: (error: HttpErrorResponse) => this.failed(`${connection.name} was not connected. ${connectFailureSentence(error?.error?.code, getConnectionDisplayTarget(connection))}`)
    });
  }

  private failed(sentence: string): void {
    this.snackBar.open(sentence, 'Close', { duration: 8000 });
    this.connections.refreshOpen();
  }
}
