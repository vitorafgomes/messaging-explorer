import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { forkJoin } from 'rxjs';
import { ConnectionGroupService, ConnectionService, HiddenConnectionsService } from '../../core/services';
import { EnvironmentChipComponent } from '../../shared/environment-chip.component';
import { EntitiesTreeComponent } from './entities-tree.component';

/** One open connection as its block names it. */
interface Block {
  id: string;
  name: string;
  target: string;
  environment: string | null;
  isProduction: boolean;
  /** Whether its environment was read; the chip is drawn only then, never guessed. */
  known: boolean;
  /** Whether its entities are shown. */
  open: boolean;
  /** Whether it is the connection the app works on. */
  working: boolean;
}

/**
 * The side of Entities: the tree of the connection the app works on. When several connections are open, one block
 * for each, named by its environment, its name and its broker, each with the tree of its own connection, so the
 * same name on two brokers stays under its own. The head of a block hides or shows its entities without
 * disconnecting it, and what is hidden is remembered. One filter and one Refresh above the blocks serve every tree. A hidden tree stays as it was read, so showing it again reads
 * nothing from the broker.
 */
@Component({
  selector: 'app-connection-blocks',
  standalone: true,
  imports: [MatIconModule, MatButtonModule, MatTooltipModule, EnvironmentChipComponent, EntitiesTreeComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (blocks().length < 2) {
      <app-entities-tree />
    } @else {
      <div class="blocks-header">
        <label class="filter">
          <mat-icon fontIcon="search" aria-hidden="true" />
          <input type="text" aria-label="Filter entities by name" placeholder="Filter by name" autocomplete="off"
                 [value]="filter()" (input)="filter.set($any($event.target).value)">
        </label>
        <button mat-icon-button type="button" aria-label="Refresh entities" matTooltip="Refresh entities" (click)="refreshAt.set(refreshAt() + 1)">
          <mat-icon fontIcon="refresh" />
        </button>
      </div>
      <div class="blocks">
        @for (block of blocks(); track block.id) {
          <section class="block" [class.working]="block.working" [attr.aria-label]="block.name">
            <button type="button" class="block-head" [attr.aria-pressed]="block.open" [title]="block.open ? 'Hide' : 'Show'"
                    [attr.aria-label]="(block.open ? 'Hide the entities of ' : 'Show the entities of ') + block.name" (click)="toggle(block)">
              @if (block.known) {
                <app-environment-chip [name]="block.environment" [isProduction]="block.isProduction" />
              }
              <span class="block-name"><strong>{{ block.name }}</strong><span class="block-target">{{ block.target }}</span></span>
              <mat-icon aria-hidden="true">{{ block.open ? 'visibility' : 'visibility_off' }}</mat-icon>
            </button>
            <div class="block-tree" [hidden]="!block.open"><app-entities-tree [connectionId]="block.id" [sharedFilter]="filter()" [refreshAt]="refreshAt()" /></div>
          </section>
        }
      </div>
    }
  `,
  styles: `
    :host { display: flex; flex-direction: column; height: 100%; min-height: 0; }
    .blocks-header { display: flex; align-items: center; gap: 4px; padding: 12px 8px 8px; border-bottom: 1px solid var(--mat-sys-outline-variant); }
    .filter {
      display: flex; flex: 1; align-items: center; gap: 8px; min-width: 0; height: 40px; padding: 0 12px; border-radius: 8px;
      background: var(--mat-sys-surface-container-high); color: var(--mat-sys-on-surface-variant);
    }
    .filter input { flex: 1; min-width: 0; border: 0; outline: 0; background: transparent; color: var(--mat-sys-on-surface); font: inherit; }
    .filter mat-icon { flex: none; font-size: 18px; width: 18px; height: 18px; }
    .blocks { flex: 1 1 0; min-height: 0; overflow-x: hidden; overflow-y: auto; display: flex; flex-direction: column; gap: 2px; padding: 4px; }
    .block { display: flex; flex-direction: column; }
    .block-head {
      display: flex; align-items: center; gap: 8px; width: 100%; min-height: 48px; box-sizing: border-box; margin-top: 6px; padding: 6px 8px;
      border: 1px solid var(--mat-sys-outline-variant); border-radius: 8px; background: var(--mat-sys-surface); color: var(--mat-sys-on-surface);
      font: inherit; text-align: left; cursor: pointer;
    }
    .block-head:hover { background: var(--mat-sys-surface-container); }
    .block.working .block-head { border-color: var(--mat-sys-primary); }
    .block-head mat-icon { flex: none; color: var(--mat-sys-on-surface-variant); font-size: 18px; width: 18px; height: 18px; }
    .block-name { display: flex; flex-direction: column; flex: 1 1 auto; min-width: 0; }
    .block-name strong { font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .block-target { font: var(--mat-sys-body-small); color: var(--mat-sys-on-surface-variant); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .block-tree app-entities-tree { display: block; height: auto; }
  `,
})
export class ConnectionBlocksComponent {
  private readonly connections = inject(ConnectionService);
  private readonly groups = inject(ConnectionGroupService);
  private readonly hiddenConnections = inject(HiddenConnectionsService);
  private readonly status = toSignal(this.connections.connectionStatus$);
  /** The text of the one filter above the blocks; every tree shows what it leaves. */
  readonly filter = signal('');
  /** Counts the presses of the one Refresh; every tree reads again on a new number. */
  readonly refreshAt = signal(0);
  private readonly stored = signal<Map<string, { name: string; environment: string | null; isProduction: boolean }>>(new Map());

  readonly blocks = computed<Block[]>(() => {
    this.status();
    const working = this.connections.currentConnectionId;
    return this.connections.open().filter(open => !!open.connectionId).map(open => {
      const known = this.stored().get(open.connectionId!);
      return {
        id: open.connectionId!, target: open.target, name: known?.name ?? open.target, known: !!known,
        environment: known?.environment ?? null, isProduction: known?.isProduction ?? false,
        open: !this.hiddenConnections.isHidden(open.connectionId!), working: open.connectionId === working
      };
    });
  });

  constructor() {
    effect(() => {
      if (this.connections.open().length < 2) return;
      untracked(() => forkJoin([this.connections.getConnections(), this.groups.getGroups()]).subscribe({
        next: ([all, groups]) => this.stored.set(new Map(all.map(connection => {
          const environment = groups.find(group => group.id === connection.environmentId);
          return [connection.id, { name: connection.name, environment: environment?.name ?? null, isProduction: !!environment?.isProduction }];
        }))),
        error: () => undefined
      }));
    });
  }

  /** Hides the entities of a block that shows them, or shows them again; neither closes nor switches a connection. */
  toggle(block: Block): void {
    this.hiddenConnections.toggle(block.id);
  }
}
