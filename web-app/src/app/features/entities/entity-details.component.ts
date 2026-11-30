import { Component, computed, inject, signal, DestroyRef } from '@angular/core';
import { CommonModule, formatDate as formatDateText } from '@angular/common';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatMenuModule } from '@angular/material/menu';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatTabsModule } from '@angular/material/tabs';
import { MatButtonModule } from '@angular/material/button';
import { MatDividerModule } from '@angular/material/divider';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { delay } from 'rxjs/operators';
import { EntitySelection, QueueInfo, TopicInfo, SubscriptionInfo, TreeNode, SubscriptionNodeData } from '../../core/models';
import { EntitySelectionService, QueueService, TopicService, ConnectionService, ResubmitRun, ResubmitRunService, TreeDataBuilderService, EntityCounts, EntityCountsService, forConnection, SELECTION_CONNECTION } from '../../core/services';
import { SendMessageDialogComponent, SendMessageDialogData } from '../messages/send-message-dialog.component';
import { ImportMessagesDialogComponent } from '../messages/import-messages-dialog.component';
import { ViewMessagesDialogComponent } from '../messages/view-messages-dialog.component';
import { ConfirmDialogComponent, ConfirmDialogData } from '../../shared/confirm-dialog.component';
import { TransferMonitorComponent } from './transfer-monitor.component';
import { ContinuousResubmitDialogComponent, ContinuousResubmitDialogData } from '../messages/continuous-resubmit-dialog.component';
import { ProviderService } from '../../core/services/provider.service';
import { ProviderCapabilities, getProviderMetadata } from '../../core/models/provider.model';
import { MAX_TIMESPAN_DAYS, parseDuration } from './duration';
import { EntityAdminActionsComponent } from './entity-admin-actions.component';
import { SubscriptionRulesComponent } from './subscription-rules.component';
import { EntitySessionsComponent } from './entity-sessions.component';
import { NamespacePropertiesComponent } from './namespace-properties.component';
import { MatTableModule } from '@angular/material/table';
import { HttpErrorResponse } from '@angular/common/http';
import { EntityFormDialogComponent, EntityFormDialogData } from './entity-form-dialog.component';
import { TopicCancelScheduledDialogComponent, TopicCancelScheduledDialogData } from './topic-cancel-scheduled-dialog.component';
import { CancelScheduledDialogComponent, CancelScheduledDialogData } from '../messages/cancel-scheduled-dialog.component';
import { BulkOperationResultsDialogComponent, BulkOperationResultsDialogData } from '../../shared/components/bulk-operation-results-dialog/bulk-operation-results-dialog.component';
import { messageCallFailure } from '../messages/message-call-failure';

const NOT_SET = 'Not set';

/** A property of an entity as shown: its label and its value as text. */
type PropertyRow = [label: string, value: string];

@Component({
  selector: 'app-entity-details',
  standalone: true,
  imports: [
    CommonModule,
    MatSnackBarModule,
    MatDialogModule,
    MatMenuModule,
    MatIconModule,
    MatTooltipModule,
    MatTabsModule,
    MatButtonModule,
    MatDividerModule,
    MatProgressSpinnerModule,
    TransferMonitorComponent,
    EntityAdminActionsComponent,
    SubscriptionRulesComponent,
    EntitySessionsComponent,
    NamespacePropertiesComponent,
    MatTableModule
  ],
  template: `
    <ng-template #propertyTable let-rows>
      <div class="property-columns">
        @for (column of halves(rows); track $index) {
          <table class="property-grid info-table">
            <tbody>
              @for (row of column; track row[0]) {
                <tr class="property form-section">
                  <th scope="row" class="property-label section-header label-cell">{{ row[0] }}</th>
                  <td class="property-value value-cell" [class.not-set]="row[1] === notSet">{{ row[1] }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </ng-template>

    <div class="details-container">
      @if (state$ | async; as state) {
        @if (state.loading) {
          @if (state.loadingNode; as loadingNode) {
            <header class="entity-header">
              <div class="entity-title">
                <span class="entity-kind">{{ kindLabel(loadingNode.type) }}</span>
                <h2>{{ loadingNode.name }}</h2>
              </div>
            </header>
          }
          <div class="details-state" role="status">
            <mat-progress-spinner mode="indeterminate" diameter="32" aria-hidden="true" />
            <p>Loading the {{ word(state.loadingNode?.type ?? 'entity') }} from {{ connectionTarget }}</p>
          </div>
          <div class="placeholder-cards" aria-hidden="true"><div></div><div></div><div></div><div></div></div>
          <div class="placeholder-lines" aria-hidden="true"><div></div><div></div><div></div></div>
        } @else if (!state.selection) {
          <div class="details-state">
            <mat-icon class="state-icon" fontIcon="touch_app" aria-hidden="true" />
            <h3>Select an entity</h3>
            <p>Choose a queue, {{ terms().topic }} or {{ terms().subscription }} from the tree to see its counts, its properties and its messages.</p>
            <p class="namespace-counts" data-testid="namespace-counts">{{ namespaceCounts() }}</p>
            @if (providerService.capabilities(); as capabilities) {
              @if (capabilities.supportsNamespaceProperties === true) {
                <app-namespace-properties />
              } @else {
                <p data-testid="namespace-properties-none">No namespace properties: {{ capabilities.providerDisplayName }} does not declare them.</p>
              }
            }
            @if (canAdminister()) {
              <div class="state-actions">
                <button matButton="tonal" type="button" (click)="create('queue')"><mat-icon fontIcon="add" />Create queue</button>
                <button mat-button type="button" (click)="create('topic')">Create topic</button>
              </div>
            }
          </div>
        } @else if (state.selection.type === 'category') {
          <div class="details-state">
            <mat-icon class="state-icon" fontIcon="folder" aria-hidden="true" />
            <h2>{{ state.selection.node.name }}</h2>
            <p>{{ state.selection.node.children?.length || 0 }} items</p>
          </div>
        } @else if (state.error) {
          <div class="panel">
            <header class="entity-header">
              <div class="entity-title">
                <span class="entity-kind">{{ kindLabel(state.selection.type) }}</span>
                <h2>{{ state.selection.node.name }}</h2>
              </div>
            </header>
            <section class="error-panel" role="alert">
              <mat-icon fontIcon="error" aria-hidden="true" />
              <div class="error-text">
                <h3>Could not load the {{ word(state.selection.type) }} {{ state.selection.node.name }}</h3>
                <p>{{ state.error }}</p>
                <p>The details could not be read. Check the entity before acting on it again.</p>
                <button mat-stroked-button type="button" (click)="refresh()"><mat-icon fontIcon="refresh" />Retry</button>
              </div>
            </section>
          </div>
        } @else if (state.selection.type === 'topic' && state.selection.entity) {
          @let topicEntity = $any(state.selection.entity);
          <div class="panel">
            <header class="entity-header">
              <div class="entity-title">
                <span class="entity-kind">{{ term('topic') }}</span>
                <div class="name-row">
                  <h2>{{ topicEntity.name }}</h2>
                  <app-entity-admin-actions part="status" kind="topic" [entity]="topicEntity" />
                </div>
              </div>
              <div class="entity-actions">
                <button mat-flat-button type="button" (click)="sendMessage()"><mat-icon fontIcon="send" />Send</button>
                @if (canAdminister()) {
                  <button matButton="tonal" type="button" (click)="create('subscription', topicEntity.name)"><mat-icon fontIcon="add" />Create subscription</button>
                }
                <app-entity-admin-actions kind="topic" [entity]="topicEntity" />
                @if (canAdminister() || supports('supportsScheduledMessages')) {
                  <button mat-icon-button type="button" [matMenuTriggerFor]="topicMenu" aria-label="More actions" matTooltip="More actions">
                    <mat-icon fontIcon="more_vert" />
                  </button>
                  <mat-menu #topicMenu="matMenu" xPosition="before" class="entity-more-menu">
                    <div class="menu-caption">Cannot be undone</div>
                    @if (supports('supportsScheduledMessages')) {
                      <button mat-menu-item type="button" class="danger" (click)="cancelTopicScheduled()"><mat-icon fontIcon="event_busy" />Cancel scheduled messages</button>
                    }
                    @if (canAdminister()) {
                      <button mat-menu-item type="button" class="danger" (click)="deleteEntity()"><mat-icon fontIcon="delete" />Delete topic</button>
                    }
                  </mat-menu>
                }
              </div>
            </header>
            <mat-tab-group animationDuration="0ms" [preserveContent]="true" mat-stretch-tabs="false" mat-align-tabs="start">
              <mat-tab [label]="term('subscription') + 's (' + (topicEntity.subscriptions?.length ?? 0) + ')'">
                <table mat-table [dataSource]="topicEntity.subscriptions ?? []" class="subscriptions">
                  <ng-container matColumnDef="name">
                    <th mat-header-cell *matHeaderCellDef>{{ term('subscription') }}</th>
                    <td mat-cell *matCellDef="let sub"><button type="button" class="link" (click)="openSubscription(topicEntity.name, sub.name)">{{ sub.name }}</button></td>
                  </ng-container>
                  <ng-container matColumnDef="active">
                    <th mat-header-cell *matHeaderCellDef class="number">Active</th>
                    <td mat-cell *matCellDef="let sub" class="number">{{ sub.activeMessageCount | number }}</td>
                  </ng-container>
                  <ng-container matColumnDef="deadLetter">
                    <th mat-header-cell *matHeaderCellDef class="number">Dead-letter</th>
                    <td mat-cell *matCellDef="let sub" class="number">
                      @if (sub.deadLetterMessageCount > 0) {
                        <span class="count-chip dead-letter"><mat-icon class="chip-icon" fontIcon="warning" aria-hidden="true" />{{ sub.deadLetterMessageCount | number }}</span>
                      } @else {
                        {{ sub.deadLetterMessageCount | number }}
                      }
                    </td>
                  </ng-container>
                  <ng-container matColumnDef="rules">
                    <th mat-header-cell *matHeaderCellDef class="number">Rules</th>
                    <td mat-cell *matCellDef="let sub" class="number">{{ sub.ruleCount == null ? 'Not counted' : (sub.ruleCount | number) }}</td>
                  </ng-container>
                  <ng-container matColumnDef="status">
                    <th mat-header-cell *matHeaderCellDef>Status</th>
                    <td mat-cell *matCellDef="let sub">{{ sub.status || 'Not known' }}</td>
                  </ng-container>
                  <tr mat-header-row *matHeaderRowDef="subscriptionColumns()"></tr>
                  <tr mat-row *matRowDef="let sub; columns: subscriptionColumns()"></tr>
                </table>
              </mat-tab>
              <mat-tab label="Properties">
                <ng-container *ngTemplateOutlet="propertyTable; context: { $implicit: topicProperties(topicEntity) }" />
              </mat-tab>
            </mat-tab-group>
          </div>
        } @else if (state.selection.type === 'queue' || state.selection.type === 'subscription') {
          @let isQueue = state.selection.type === 'queue';
          @let holder = $any(state.selection.entity);
          @if (holder) {
            @let active = liveActiveCount() ?? holder.activeMessageCount;
            @let deadLetter = liveDeadLetterCount() ?? holder.deadLetterMessageCount;
            <div class="panel">
              <header class="entity-header">
                <div class="entity-title">
                  <span class="entity-kind">@if (isQueue) {Queue} @else {{{ term('subscription') }} in {{ terms().topic }} <button type="button" class="link" (click)="openTopic(holder.topicName)">{{ holder.topicName }}</button>}</span>
                  <div class="name-row">
                    <h2>{{ holder.name || state.selection.node.name }}</h2>
                    <app-entity-admin-actions part="status" [kind]="isQueue ? 'queue' : 'subscription'" [entity]="holder" />
                  </div>
                </div>
                <div class="entity-actions">
                  <button mat-flat-button type="button" (click)="viewMessages()"><mat-icon fontIcon="visibility" />View messages</button>
                  <button matButton="tonal" type="button" (click)="sendMessage()"><mat-icon fontIcon="send" />{{ isQueue ? 'Send' : 'Send to ' + terms().topic }}</button>
                  <app-entity-admin-actions [kind]="isQueue ? 'queue' : 'subscription'" [entity]="holder" />
                  <button mat-icon-button type="button" [matMenuTriggerFor]="moreMenu" aria-label="More actions" matTooltip="More actions">
                    <mat-icon fontIcon="more_vert" />
                  </button>
                  <mat-menu #moreMenu="matMenu" xPosition="before" class="entity-more-menu">
                    @if (isQueue) {
                      <button mat-menu-item type="button" (click)="importMessages()">Import messages</button>
                    }
                    @if (supports('supportsDeadLetterQueue')) {
                      <button mat-menu-item type="button" (click)="openAutoResubmit()" [disabled]="deadLetter === 0">
                        Resubmit dead-letter <span class="menu-count">{{ deadLetter | number }}</span>
                      </button>
                    }
                    <mat-divider />
                    <div class="menu-caption">Cannot be undone</div>
                    <button mat-menu-item type="button" class="danger" (click)="purgeMessages('active')" [disabled]="active === 0">
                      <mat-icon fontIcon="delete" />Purge active messages <span class="menu-count">{{ active | number }}</span>
                    </button>
                    @if (supports('supportsDeadLetterQueue')) {
                      <button mat-menu-item type="button" class="danger" (click)="purgeMessages('deadletter')" [disabled]="deadLetter === 0">
                        <mat-icon fontIcon="delete" />Purge dead-letter <span class="menu-count">{{ deadLetter | number }}</span>
                      </button>
                    }
                    @if (canAdminister()) {
                      <button mat-menu-item type="button" class="danger" (click)="deleteEntity()"><mat-icon fontIcon="delete" />Delete {{ isQueue ? 'queue' : 'subscription' }}</button>
                    }
                  </mat-menu>
                </div>
              </header>

              @if (!countsReported()) {
                <p class="counts-note" role="note" data-testid="no-counts-note">
                  <mat-icon fontIcon="info" aria-hidden="true" />
                  This broker does not report message counts, so none is shown. Open a card to read the messages.
                </p>
              }
              <div class="entity-stats">
                <div class="stat-card metric-card clickable" role="button" tabindex="0"
                  [attr.aria-label]="countsReported() ? 'View the ' + active + ' active messages' : 'View the active messages'"
                  (click)="viewMessages(0)"
                  (keydown.enter)="viewMessages(0)"
                  (keydown.space)="$event.preventDefault(); viewMessages(0)">
                  <span class="stat-label">Active</span>
                  <span class="stat-value metric-value">{{ countsReported() ? (active | number) : '—' }}</span>
                  <span class="stat-note">Open the active messages</span>
                </div>
                <app-transfer-monitor
                  [topicName]="isQueue ? null : holder.topicName"
                  [entityName]="holder.name"
                  (countsRead)="onCountsRead($event)" />
                @if (supports('supportsDeadLetterQueue')) {
                  <div class="dead-letter-card" [class.warning]="deadLetter > 0">
                    <div class="stat-card metric-card clickable" role="button" tabindex="0"
                      [attr.aria-label]="countsReported() ? 'View the ' + deadLetter + ' dead-letter messages' : 'View the dead-letter messages'"
                      (click)="viewMessages(1)"
                      (keydown.enter)="viewMessages(1)"
                      (keydown.space)="$event.preventDefault(); viewMessages(1)">
                      <span class="stat-label">@if (deadLetter > 0) {<mat-icon class="label-icon" fontIcon="warning" aria-hidden="true" />}Dead-letter</span>
                      <span class="stat-value metric-value">{{ countsReported() ? (deadLetter | number) : '—' }}</span>
                      <span class="stat-note">{{ !countsReported() ? 'Open the dead-letter messages' : deadLetter > 0 ? 'Open to resubmit or delete' : 'None waiting' }}</span>
                    </div>
                    @if (autoResubmitRun(); as run) {
                      <div class="run-line">
                        <mat-progress-spinner mode="indeterminate" diameter="14" aria-hidden="true" />
                        <span class="run-progress">Resubmit {{ run.progress().status }}: {{ run.progress().read | number }} of {{ run.progress().total | number }}</span>
                        <button mat-button type="button" (click)="openAutoResubmit()">Open run</button>
                        <button mat-button type="button" (click)="run.stop()"><mat-icon fontIcon="stop" />Stop</button>
                      </div>
                    } @else if (holder.deadLetterMessageCount > 0) {
                      <button mat-stroked-button type="button" class="auto-resubmit" (click)="openAutoResubmit()">
                        <mat-icon fontIcon="replay" />Auto resubmit
                      </button>
                    }
                  </div>
                }
                @if (isQueue && supports('supportsScheduledMessages') && countsReported() && holder.scheduledMessageCount > 0) {
                  <div class="stat-card metric-card clickable" role="button" tabindex="0"
                    [attr.aria-label]="'View the ' + holder.scheduledMessageCount + ' scheduled messages'"
                    (click)="viewMessages(0, 'Scheduled')"
                    (keydown.enter)="viewMessages(0, 'Scheduled')"
                    (keydown.space)="$event.preventDefault(); viewMessages(0, 'Scheduled')">
                    <span class="stat-label">Scheduled</span>
                    <span class="stat-value metric-value">{{ holder.scheduledMessageCount | number }}</span>
                    <span class="stat-note">Not yet deliverable</span>
                  </div>
                }
                @if (supports('supportsAutoForwarding') && countsReported()) {
                  <div class="stat-card metric-card">
                    <span class="stat-label">Transfer</span>
                    <span class="stat-value metric-value">{{ (holder.transferMessageCount ?? 0) | number }}</span>
                    <span class="stat-note">Waiting to be forwarded</span>
                  </div>
                }
                @if (supports('supportsAutoForwarding') && supports('supportsDeadLetterQueue') && countsReported() && (holder.transferDeadLetterMessageCount ?? 0) > 0) {
                  <div class="stat-card metric-card"
                    [class.clickable]="transferDeadLetterReachable()"
                    [attr.role]="transferDeadLetterReachable() ? 'button' : null"
                    [attr.tabindex]="transferDeadLetterReachable() ? 0 : null"
                    [attr.aria-label]="transferDeadLetterReachable() ? 'View the ' + (holder.transferDeadLetterMessageCount ?? 0) + ' transfer dead-letter messages' : null"
                    (click)="openTransferDeadLetter()"
                    (keydown.enter)="openTransferDeadLetter()"
                    (keydown.space)="$event.preventDefault(); openTransferDeadLetter()">
                    <span class="stat-label">Transfer dead-letter</span>
                    <span class="stat-value metric-value">{{ (holder.transferDeadLetterMessageCount ?? 0) | number }}</span>
                    <span class="stat-note">Could not be forwarded</span>
                  </div>
                }
                @if (isQueue) {
                  <div class="stat-card metric-card">
                    <span class="stat-label">Size</span>
                    <span class="stat-value metric-value">{{ formatSize(holder.sizeInBytes) }}</span>
                    <span class="stat-note">{{ holder.maxSizeInMegabytes ? 'Max Size ' + megabytes(holder.maxSizeInMegabytes) : '' }}</span>
                  </div>
                }
              </div>
              @if (isQueue) {
                <mat-tab-group [selectedIndex]="queueTab()" (selectedIndexChange)="setQueueTab($event)" animationDuration="0ms" [preserveContent]="true" mat-stretch-tabs="false" mat-align-tabs="start">
                  <mat-tab label="Properties">
                    <ng-container *ngTemplateOutlet="propertyTable; context: { $implicit: queueProperties(holder) }" />
                  </mat-tab>
                  @if (holder.requiresSession && supports('supportsSessions')) {
                    <mat-tab label="Sessions">
                      <ng-template matTabContent>
                        @if (sessionsOpened()) {
                          <app-entity-sessions [entity]="{ queueName: holder.name }" />
                        }
                      </ng-template>
                    </mat-tab>
                  } @else if (holder.requiresSession) {
                    <mat-tab [disabled]="true">
                      <ng-template mat-tab-label><span class="sessions-off" [title]="noSessions()">Sessions</span></ng-template>
                    </mat-tab>
                  }
                </mat-tab-group>
              } @else {
                @let hasSessions = holder.requiresSession && supports('supportsSessions');
                <nav mat-tab-nav-bar [tabPanel]="subscriptionPanel" animationDuration="0ms" [attr.aria-label]="'Sections of the ' + terms().subscription" mat-stretch-tabs="false" mat-align-tabs="start">
                  <button mat-tab-link type="button" [active]="activeSubscriptionTab() === 'description'" (click)="setSubscriptionTab('description')">Properties</button>
                  @if (hasSessions) {
                    <button mat-tab-link type="button" [active]="activeSubscriptionTab() === 'sessions'" (click)="setSubscriptionTab('sessions')">Sessions</button>
                  } @else if (holder.requiresSession) {
                    <button mat-tab-link type="button" class="sessions-off" [disabled]="true" [title]="noSessions()">Sessions</button>
                  }
                  <button mat-tab-link type="button" [active]="activeSubscriptionTab() === 'rules'" (click)="setSubscriptionTab('rules')">{{ rulesLabel() }}</button>
                </nav>
                <mat-tab-nav-panel #subscriptionPanel>
                  <div [hidden]="activeSubscriptionTab() !== 'description'" id="subscription-description-tab">
                    <ng-container *ngTemplateOutlet="propertyTable; context: { $implicit: subscriptionProperties(holder) }" />
                  </div>
                  <div [hidden]="activeSubscriptionTab() !== 'rules'" id="subscription-rules-tab">
                    <app-subscription-rules [subscription]="holder" (rulesRead)="rulesCount.set($event)" />
                  </div>
                  @if (hasSessions && sessionsOpened()) {
                    <div [hidden]="activeSubscriptionTab() !== 'sessions'">
                      <app-entity-sessions [entity]="{ topicName: holder.topicName, subscriptionName: holder.name }" />
                    </div>
                  }
                </mat-tab-nav-panel>
              }
            </div>
          } @else if (!isQueue) {
            <div class="details-state" role="status">
              <mat-progress-spinner mode="indeterminate" diameter="32" aria-hidden="true" />
              <p>Loading {{ terms().subscription }} details...</p>
            </div>
          }
        }
      }
    </div>
  `,
  styleUrl: './entity-details.component.scss',
  providers: [{
    provide: SELECTION_CONNECTION,
    useFactory: () => {
      const selection = inject(EntitySelectionService);
      return () => selection.currentSelection?.connectionId;
    }
  }]
})
export class EntityDetailsComponent {
  private selectionService = inject(EntitySelectionService);
  private connectionService = inject(ConnectionService);
  private readonly treeData = inject(TreeDataBuilderService);
  private readonly allQueues = inject(QueueService);
  private readonly allTopics = inject(TopicService);

  /** The queue calls of the connection the selected entity belongs to. */
  private get queueService(): QueueService {
    return forConnection(this.allQueues, this.selection?.connectionId);
  }

  /** The topic calls of the connection the selected entity belongs to. */
  private get topicService(): TopicService {
    return forConnection(this.allTopics, this.selection?.connectionId);
  }

  /** The connection of the selected entity, as the data of a dialog opened on it; nothing when it names none. */
  private get onConnection(): { connectionId?: string } {
    const connectionId = this.selection?.connectionId;
    return connectionId ? { connectionId } : {};
  }
  private snackBar = inject(MatSnackBar);
  private dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly providerService = inject(ProviderService);
  private readonly resubmitRuns = inject(ResubmitRunService);

  readonly notSet = NOT_SET;
  /** What the connection holds, as the empty state of the Main artboard says it. */
  namespaceCounts(): string {
    const { queues, topics, subscriptions } = this.treeData.loadedCounts(this.connectionService.currentConnectionId);
    const plural = (n: number, noun: string) => `${n.toLocaleString()} ${noun}${n === 1 ? '' : 's'}`;
    return `${this.connectionService.currentTarget ?? 'This connection'} holds ${plural(queues, 'queue')} and ${plural(topics, this.terms().topic)} with ${plural(subscriptions, this.terms().subscription)}.`;
  }

  /** The columns of a topic's Subscriptions table, as the Main artboard draws them; Rules only where the provider has rules. */
  readonly subscriptionColumns = computed(() => [
    'name', 'active', 'deadLetter',
    ...(this.providerService.capabilities()?.supportsSubscriptionRules ? ['rules'] : []),
    'status',
  ]);

  /** Create and delete are offered only when the connected broker's API explicitly declares entity administration. */
  readonly canAdminister = computed(() => this.providerService.capabilities()?.supportsEntityUpdate === true);

  /** How many rules the subscription shown has, as last read; null when they could not be read. */
  readonly rulesCount = signal<number | null>(null);

  /** "Rules (n)" once the rules were read; "Rules" when they could not be. */
  readonly rulesLabel = computed(() => {
    const count = this.rulesCount();
    return count === null ? 'Rules' : `Rules (${count})`;
  });

  private readonly counts = inject(EntityCountsService);

  // Live counts of the queue or subscription shown (updated by TransferMonitorComponent polling)
  liveActiveCount = signal<number | null>(null);
  liveDeadLetterCount = signal<number | null>(null);

  // Tab navigation state
  activeSubscriptionTab = signal<'description' | 'rules' | 'sessions'>('description');
  queueTab = signal(0);
  /** The Sessions tab was opened for the entity shown; its list is kept until another entity or a reload. */
  sessionsOpened = signal(false);
  private shownEntityKey: string | null = null;

  // Description tab style selector
  descriptionStyle: 'cards' | 'infobox' | 'list' | 'hybrid' = 'cards';

  // Use observables directly with async pipe
  state$ = this.selectionService.state$;

  constructor() {
    this.state$.pipe(
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(state => {
      const key = state.selection ? `${state.selection.type}/${state.selection.node?.id}` : null;
      if (state.loading || key !== this.shownEntityKey) this.sessionsOpened.set(false);
      this.shownEntityKey = key;
      // Reset tabs and live counts when entity changes
      this.activeSubscriptionTab.set('description');
      this.queueTab.set(0);
      this.liveActiveCount.set(null);
      this.liveDeadLetterCount.set(null);
      const rules = state.selection?.type === 'subscription' ? (state.selection.entity as SubscriptionInfo | undefined)?.rules : undefined;
      this.rulesCount.set(Array.isArray(rules) ? rules.length : null);
    });
  }

  /** False on a broker that answers no message counts, such as the Service Bus emulator: a card then shows no number. */
  readonly countsReported = computed(() => this.providerService.capabilities()?.supportsMessageCounts !== false);

  /** False only when the connected broker declares it lacks the feature. */
  supports(feature: keyof ProviderCapabilities): boolean {
    return this.providerService.capabilities()?.[feature] !== false;
  }

  /** Why a session entity has no Sessions tab to open, in the words of the provider. */
  noSessions(): string {
    return `${this.providerService.getSelectedProviderDisplayName()} does not offer sessions`;
  }

  /** The transfer dead-letter queue opens only when the API itself said it supports it. */
  transferDeadLetterReachable(): boolean {
    return this.providerService.capabilities()?.supportsTransferDeadLetter === true;
  }

  openTransferDeadLetter() {
    if (this.transferDeadLetterReachable()) {
      this.viewMessages(2);
    }
  }

  get selection(): EntitySelection | null {
    return this.selectionService.currentSelection;
  }

  get loading(): boolean {
    return this.selectionService.isLoading;
  }

  get queue(): QueueInfo | null {
    const sel = this.selectionService.currentSelection;
    return sel?.type === 'queue' ? sel.entity as QueueInfo : null;
  }

  get topic(): TopicInfo | null {
    const sel = this.selectionService.currentSelection;
    return sel?.type === 'topic' ? sel.entity as TopicInfo : null;
  }

  get subscription(): SubscriptionInfo | null {
    const sel = this.selectionService.currentSelection;
    return sel?.type === 'subscription' ? sel.entity as SubscriptionInfo : null;
  }

  /** A size in megabytes with its thousands grouped: "1,024 MB". */
  megabytes(value: number): string {
    return `${value.toLocaleString('en-US')} MB`;
  }

  formatSize(bytes: number): string {
    if (bytes === 0) return '0 B';
    const k = 1024;
    const sizes = ['B', 'KB', 'MB', 'GB'];
    const i = Math.floor(Math.log(bytes) / Math.log(k));
    return parseFloat((bytes / Math.pow(k, i)).toFixed(2)) + ' ' + sizes[i];
  }

  calculateFreeSpace(currentSizeBytes: number, maxSizeMB: number): string {
    if (!currentSizeBytes || !maxSizeMB) return 'N/A';
    const maxSizeBytes = maxSizeMB * 1024 * 1024; // Convert MB to bytes
    const freeSpaceBytes = maxSizeBytes - currentSizeBytes;
    if (freeSpaceBytes < 0) return '0 B (Overused)';
    return this.formatSize(freeSpaceBytes);
  }

  formatDuration(durationString: string | null | undefined): string {
    if (!durationString) return NOT_SET;
    const duration = parseDuration(durationString);
    if (duration.days >= MAX_TIMESPAN_DAYS) return 'Never';
    const parts: string[] = [];

    if (duration.days > 0) parts.push(`${duration.days}d`);
    if (duration.hours > 0) parts.push(`${duration.hours}h`);
    if (duration.minutes > 0) parts.push(`${duration.minutes}m`);
    if (duration.seconds > 0 || duration.milliseconds > 0) {
      const secs = duration.seconds + (duration.milliseconds / 1000);
      parts.push(`${Number(secs.toFixed(3))}s`);
    }

    return parts.length > 0 ? parts.join(' ') : '0s';
  }

  /** A date in UTC; an absent date, or the .NET default of year 1, is not set. */
  formatDate(value: Date | string | null | undefined): string {
    if (!value || new Date(value).getUTCFullYear() <= 1) return NOT_SET;
    return formatDateText(value, 'medium', 'en-US', 'UTC');
  }

  enabledText(value: boolean | null | undefined): string {
    if (value == null) return NOT_SET;
    return value ? 'Enabled' : 'Disabled';
  }

  duplicateDetectionText(entity: { requiresDuplicateDetection?: boolean; duplicateDetectionHistoryTimeWindow?: string }): string {
    if (entity.requiresDuplicateDetection == null) return NOT_SET;
    return entity.requiresDuplicateDetection
      ? `Enabled, window ${this.formatDuration(entity.duplicateDetectionHistoryTimeWindow)}`
      : 'Disabled';
  }

  /** The host or namespace the panel reads from, as the toolbar names it. */
  get connectionTarget(): string {
    return this.connectionService.currentTarget ?? 'this connection';
  }

  kindLabel(type: string): string {
    const word = this.word(type);
    return word.charAt(0).toUpperCase() + word.slice(1);
  }

  /** The connected broker's word for a kind of entity: a topic and a subscription in its own terms, any other kind as it is. */
  word(type: string): string {
    return type === 'topic' || type === 'subscription' ? this.terms()[type] : type;
  }

  /** The connected broker's words for a topic and a subscription: exchange and binding on RabbitMQ. */
  terms() {
    return getProviderMetadata(this.providerService.selectedProvider).terms;
  }

  /** One of those words with its first letter in upper case, for a heading. */
  term(kind: 'topic' | 'subscription'): string {
    return this.kindLabel(kind);
  }

  /** The rows in two columns, the first one longer when the count is odd. */
  halves(rows: PropertyRow[]): PropertyRow[][] {
    const half = Math.ceil(rows.length / 2);
    return [rows.slice(0, half), rows.slice(half)];
  }

  /** The rows a broker has: one whose concept the provider declares it lacks, or whose value is the "none" of a limit, is left out. */
  private rowsShown(rows: (PropertyRow | false)[]): PropertyRow[] {
    return rows.filter((row): row is PropertyRow => row !== false);
  }

  private hasNoLock(duration: string | null | undefined): boolean {
    if (!duration) return false;
    const { days, hours, minutes, seconds, milliseconds } = parseDuration(duration);
    return days + hours + minutes + seconds + milliseconds === 0;
  }

  queueProperties(queue: QueueInfo): PropertyRow[] {
    return this.rowsShown([
      queue.maxDeliveryCount !== 0 && ['Max Delivery Count', queue.maxDeliveryCount != null ? String(queue.maxDeliveryCount) : NOT_SET],
      !this.hasNoLock(queue.lockDuration) && ['Lock Duration', this.formatDuration(queue.lockDuration)],
      ['Message TTL', this.formatDuration(queue.defaultMessageTimeToLive)],
      queue.maxSizeInMegabytes !== 0 && ['Max Size', queue.maxSizeInMegabytes != null ? `${this.megabytes(queue.maxSizeInMegabytes)}` : NOT_SET],
      this.supports('supportsSessions') && ['Requires Session', queue.requiresSession ? 'Yes' : 'No'],
      ['Partitioning', queue.enablePartitioning ? 'Enabled' : 'Disabled'],
      ['Status', queue.status || NOT_SET],
      ['Dead-lettering On Expiration', this.enabledText(queue.deadLetteringOnMessageExpiration)],
      ['Auto Delete On Idle', this.formatDuration(queue.autoDeleteOnIdle)],
      this.supports('supportsAutoForwarding') && ['Forward To', queue.forwardTo || NOT_SET],
      this.supports('supportsAutoForwarding') && ['Forward Dead-lettered To', queue.forwardDeadLetteredMessagesTo || NOT_SET],
      this.supports('supportsDuplicateDetection') && ['Duplicate Detection', this.duplicateDetectionText(queue)],
      ['User Metadata', queue.userMetadata || NOT_SET],
      ['Created At (UTC)', this.formatDate(queue.createdAt)],
      ['Updated At (UTC)', this.formatDate(queue.updatedAt)],
      ['Accessed At (UTC)', this.formatDate(queue.accessedAt)]
    ]);
  }

  topicProperties(topic: TopicInfo): PropertyRow[] {
    return this.rowsShown([
      ['Status', topic.status || NOT_SET],
      topic.maxSizeInMegabytes !== 0 && ['Max Size', topic.maxSizeInMegabytes != null ? `${this.megabytes(topic.maxSizeInMegabytes)}` : NOT_SET],
      ['Message Time To Live', this.formatDuration(topic.defaultMessageTimeToLive)],
      ['Auto Delete On Idle', this.formatDuration(topic.autoDeleteOnIdle)],
      this.supports('supportsDuplicateDetection') && ['Duplicate Detection', this.duplicateDetectionText(topic)],
      ['Batched Operations', this.enabledText(topic.enableBatchedOperations)],
      ['Partitioning', this.enabledText(topic.enablePartitioning)],
      ['Support Ordering', this.enabledText(topic.supportOrdering)],
      ['User Metadata', topic.userMetadata || NOT_SET],
      ['Created At (UTC)', this.formatDate(topic.createdAt)],
      ['Updated At (UTC)', this.formatDate(topic.updatedAt)],
      ['Accessed At (UTC)', this.formatDate(topic.accessedAt)]
    ]);
  }

  subscriptionProperties(subscription: SubscriptionInfo): PropertyRow[] {
    const yesNo = (value: boolean | null | undefined) => value == null ? NOT_SET : value ? 'Yes' : 'No';
    return this.rowsShown([
      [`${this.term('topic')} Name`, subscription.topicName || NOT_SET],
      !this.hasNoLock(subscription.lockDuration) && ['Lock Duration', this.formatDuration(subscription.lockDuration)],
      subscription.maxDeliveryCount !== 0 && ['Max Delivery Count', subscription.maxDeliveryCount != null ? String(subscription.maxDeliveryCount) : NOT_SET],
      ['Default Message Time To Live', this.formatDuration(subscription.defaultMessageTimeToLive)],
      ['Auto Delete On Idle', this.formatDuration(subscription.autoDeleteOnIdle)],
      this.supports('supportsAutoForwarding') && ['Forward To', subscription.forwardTo || NOT_SET],
      this.supports('supportsAutoForwarding') && ['Forward Dead-lettered Messages To', subscription.forwardDeadLetteredMessagesTo || NOT_SET],
      ['Status', subscription.status || NOT_SET],
      this.supports('supportsSessions') && ['Enable Sessions', yesNo(subscription.requiresSession)],
      ['Enable Dead Lettering On Message Expiration', yesNo(subscription.deadLetteringOnMessageExpiration)],
      ['Enable Dead Lettering On Filter Evaluation Exceptions', yesNo(subscription.deadLetteringOnFilterEvaluationExceptions)],
      ['Enable Batched Operations', yesNo(subscription.enableBatchedOperations)],
      ['User Metadata', subscription.userMetadata || NOT_SET],
      ['Created At (UTC)', this.formatDate(subscription.createdAt)],
      ['Updated At (UTC)', this.formatDate(subscription.updatedAt)],
      ['Accessed At (UTC)', this.formatDate(subscription.accessedAt)]
    ]);
  }

  getTopicNameFromNode(node: TreeNode): string {
    const data = node.data as SubscriptionNodeData | undefined;
    return node.parent?.name || data?.topicName || 'Unknown';
  }

  refresh() {
    this.selectionService.refreshCurrentSelection();
  }

  /** Sends to the queue, to the topic, or for a subscription to the topic it belongs to. */
  sendMessage() {
    if (!this.selection) return;

    const entityType = this.selection.type === 'queue' ? 'queue' : 'topic';
    const entityName = this.selection.type === 'subscription'
      ? this.subscription?.topicName ?? (this.selection.node.data as SubscriptionNodeData).topicName
      : this.selection.node.name;

    const timeToLive = this.queue?.defaultMessageTimeToLive ?? this.topic?.defaultMessageTimeToLive;
    const data: SendMessageDialogData = { entityType, entityName, ...this.onConnection };
    if (timeToLive) {
      data.defaultTimeToLive = this.formatDuration(timeToLive);
    }
    const dialogRef = this.dialog.open(SendMessageDialogComponent, {
      width: '1100px', maxWidth: '95vw',
      data
    });

    dialogRef.afterClosed().pipe(
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(result => {
      if (result) {
        this.selectionService.refreshCurrentSelection();
      }
    });
  }

  importMessages() {
    if (!this.selection) return;

    const entityType = this.selection.type === 'queue' ? 'queue' : 'topic';
    const entityName = this.selection.node.name;

    const dialogRef = this.dialog.open(ImportMessagesDialogComponent, {
      width: '750px',
      maxWidth: '95vw',
      data: { entityType, entityName, ...this.onConnection }
    });

    dialogRef.afterClosed().pipe(
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(() => {
      this.selectionService.refreshCurrentSelection();
    });
  }

  viewMessages(initialTab?: number, initialStateFilter?: 'Scheduled') {
    if (!this.selection) return;

    let entityType: 'queue' | 'subscription';
    let entityName: string;
    let topicName: string | undefined;
    let activeMessageCount: number | undefined;
    let deadLetterMessageCount: number | undefined;
    let transferDeadLetterMessageCount: number | undefined;
    let targetDetectsDuplicates: boolean | undefined;

    if (this.selection.type === 'queue') {
      entityType = 'queue';
      entityName = this.selection.node.name;
      const queueEntity = this.selection.entity as QueueInfo;
      activeMessageCount = this.liveActiveCount() ?? queueEntity?.activeMessageCount;
      deadLetterMessageCount = this.liveDeadLetterCount() ?? queueEntity?.deadLetterMessageCount;
      transferDeadLetterMessageCount = queueEntity?.transferDeadLetterMessageCount;
      targetDetectsDuplicates = queueEntity?.requiresDuplicateDetection;
    } else if (this.selection.type === 'subscription') {
      entityType = 'subscription';
      entityName = this.selection.node.name;
      const subscriptionEntity = this.selection.entity as SubscriptionInfo;
      topicName = subscriptionEntity?.topicName;
      activeMessageCount = this.liveActiveCount() ?? subscriptionEntity?.activeMessageCount;
      deadLetterMessageCount = this.liveDeadLetterCount() ?? subscriptionEntity?.deadLetterMessageCount;
      transferDeadLetterMessageCount = subscriptionEntity?.transferDeadLetterMessageCount;
    } else {
      return;
    }

    this.dialog.open(ViewMessagesDialogComponent, {
      width: '95vw',
      maxWidth: '1400px',
      height: '90vh',
      data: {
        ...this.onConnection, entityType, entityName, topicName, activeMessageCount, deadLetterMessageCount, transferDeadLetterMessageCount, initialTab, initialStateFilter, targetDetectsDuplicates }
    }).afterClosed().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.refresh();
      this.selectionService.refreshTree();
    });
  }

  /** The automatic dead-letter resubmit running or paused on the selected queue or subscription. */
  autoResubmitRun(): ResubmitRun | undefined {
    const selection = this.selection;
    if (!selection || (selection.type !== 'queue' && selection.type !== 'subscription')) return undefined;
    const run = this.resubmitRuns.find({
      entityType: selection.type,
      entityName: selection.node.name,
      topicName: selection.type === 'subscription' ? (selection.node.data as SubscriptionNodeData)?.topicName : undefined,
      subQueue: 'deadletter'
    });
    return run?.isActive() ? run : undefined;
  }

  openAutoResubmit() {
    if (!this.selection) return;

    const data: ContinuousResubmitDialogData = {
      entityType: this.selection.type === 'queue' ? 'queue' : 'subscription',
      entityName: this.selection.node.name,
      topicName: this.selection.type === 'subscription' ? (this.selection.node.data as SubscriptionNodeData)?.topicName : undefined,
      deadLetterMessageCount: this.selection.type === 'queue'
        ? this.queue?.deadLetterMessageCount
        : this.subscription?.deadLetterMessageCount,
      targetDetectsDuplicates: this.selection.type === 'queue' ? this.queue?.requiresDuplicateDetection : undefined,
      ...this.onConnection,
    };

    const dialogRef = this.dialog.open(ContinuousResubmitDialogComponent, {
      width: '720px',
      maxWidth: '95vw',
      data,
    });

    dialogRef.afterClosed().pipe(
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(result => {
      if (result) {
        this.refresh();
      }
    });
  }

  /**
   * Asks before a purge, naming the entity, its topic for a subscription, the connection
   * target and the count: the live one when the panel has it, otherwise the one read
   * when the entity was loaded.
   */
  purgeMessages(type: 'active' | 'deadletter' = 'active') {
    if (!this.selection) return;

    const name = this.selection.node.name;
    const kind = this.selection.type === 'subscription' ? this.terms().subscription : 'queue';
    const entity = this.queue ?? this.subscription;
    const topicName = this.subscription?.topicName ?? (this.selection.node.data as SubscriptionNodeData | undefined)?.topicName;
    const where = this.selection.type === 'subscription' ? `${kind} "${name}" of ${this.terms().topic} "${topicName}"` : `queue "${name}"`;
    const messageType = type === 'deadletter' ? 'dead-letter' : 'active';
    const liveCount = type === 'deadletter' ? this.liveDeadLetterCount() : this.liveActiveCount();
    const live = liveCount !== null;
    const count = liveCount ?? (type === 'deadletter' ? entity?.deadLetterMessageCount : entity?.activeMessageCount) ?? 0;
    const countText = live ? `${count.toLocaleString()} now` : `${count.toLocaleString()} when the ${kind} was loaded`;

    const confirmData: ConfirmDialogData = {
      title: `Purge ${messageType} messages?`,
      message: `This deletes every ${messageType} message in ${where} on ${this.connectionService.currentTarget}: ${countText}. It cannot be undone.`,
      confirmText: `Purge ${count.toLocaleString()} messages`,
      confirmColor: 'warn',
      icon: 'delete_sweep',
      typedName: name,
      typedLabel: `Type the ${kind} name to confirm`,
      context: { subject: name }
    };
    const dialogRef = this.dialog.open(ConfirmDialogComponent, { data: confirmData });

    dialogRef.afterClosed().pipe(
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(result => {
      if (result) {
        this.executePurge(type);
      }
    });
  }

  /**
   * Asks before a delete through the same typed-name confirmation as a purge: the entity, its
   * topic for a subscription, the connection target and what goes with it. Deletes only once confirmed.
   */
  deleteEntity() {
    const selection = this.selection;
    if (!selection || (selection.type !== 'queue' && selection.type !== 'topic' && selection.type !== 'subscription')) return;

    const kind = selection.type;
    const name = selection.node.name;
    const topicName = this.subscription?.topicName ?? (selection.node.data as SubscriptionNodeData | undefined)?.topicName;
    const where = kind === 'subscription' ? `subscription "${name}" of topic "${topicName}"` : `${kind} "${name}"`;
    let holds: string;
    if (kind === 'topic') {
      const subscriptions = this.topic?.subscriptions?.length ?? this.topic?.subscriptionCount ?? 0;
      holds = `its ${subscriptions.toLocaleString()} subscriptions and their messages`;
    } else {
      const entity = this.queue ?? this.subscription;
      const live = this.liveActiveCount() !== null && this.liveDeadLetterCount() !== null;
      const count = (this.liveActiveCount() ?? entity?.activeMessageCount ?? 0) + (this.liveDeadLetterCount() ?? entity?.deadLetterMessageCount ?? 0);
      holds = `its ${count.toLocaleString()} messages ${live ? 'now' : `when the ${kind} was loaded`}`;
    }

    const confirmData: ConfirmDialogData = {
      title: `Delete ${kind} ${name}?`,
      message: `This deletes ${where} on ${this.connectionService.currentTarget} with ${holds}. It cannot be undone.`,
      confirmText: `Delete ${kind}`,
      confirmColor: 'warn',
      icon: 'delete',
      typedName: name,
      typedLabel: `Type the ${kind} name to confirm`,
      context: { subject: name }
    };
    this.dialog.open(ConfirmDialogComponent, { data: confirmData }).afterClosed().pipe(
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(result => {
      if (!result) return;
      const call = kind === 'queue' ? this.queueService.deleteQueue(name)
        : kind === 'topic' ? this.topicService.deleteTopic(name)
        : this.topicService.deleteSubscription(topicName!, name);
      call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: () => {
          this.snackBar.open(`Deleted the ${kind} ${name}`, 'Close', { duration: 3000 });
          this.selectionService.clearSelection();
          this.selectionService.refreshTree();
        },
        error: (error: HttpErrorResponse) => {
          this.snackBar.open(`Could not delete the ${kind} ${name}: ${error?.error?.message ?? 'the API did not answer'}`, 'Close');
        }
      });
    });
  }

  /**
   * Cancels scheduled messages of the selected topic: asks for their sequence numbers, confirms naming the topic and
   * the count with the typed name for more than one, then shows the result per sequence number.
   */
  cancelTopicScheduled() {
    if (this.selection?.type !== 'topic') return;
    const topicName = this.selection.node.name;
    const input: TopicCancelScheduledDialogData = { topicName };
    this.dialog.open(TopicCancelScheduledDialogComponent, { data: input, width: '520px', maxWidth: '95vw' }).afterClosed().pipe(
      takeUntilDestroyed(this.destroyRef)
    ).subscribe((sequenceNumbers?: number[]) => {
      if (!sequenceNumbers?.length) return;
      const confirm: CancelScheduledDialogData = { queueName: topicName, entityKind: 'topic', sequenceNumbers };
      this.dialog.open(CancelScheduledDialogComponent, { data: confirm }).afterClosed().pipe(
        takeUntilDestroyed(this.destroyRef)
      ).subscribe(confirmed => {
        if (!confirmed) return;
        this.topicService.cancelScheduledMessages(topicName, sequenceNumbers).pipe(
          takeUntilDestroyed(this.destroyRef)
        ).subscribe({
          next: result => {
            const data: BulkOperationResultsDialogData = {
              operation: 'cancel-scheduled', result, entityName: topicName, entityType: 'topic', subQueue: 'active', allowRetry: false
            };
            this.dialog.open(BulkOperationResultsDialogComponent, { data });
          },
          error: err => this.snackBar.open(messageCallFailure(err, 'Failed to cancel the scheduled messages'), 'Close', { duration: 5000 })
        });
      });
    });
  }

  /** Opens the create form for a queue, a topic, or a subscription of the given topic. */
  create(kind: 'queue' | 'topic' | 'subscription', topicName?: string) {
    const data: EntityFormDialogData = { mode: 'create', kind, topicName, ...this.onConnection };
    this.dialog.open(EntityFormDialogComponent, { data, width: '720px', maxWidth: '95vw' });
  }

  /** Selects a topic as the tree builds its node, so the tree marks it. */
  openTopic(topicName: string) {
    this.selectionService.select({ id: `topic-${topicName}`, name: topicName, type: 'topic', icon: 'topic', expandable: true, level: 1 });
  }

  /** Selects a subscription as the tree builds its node, so the tree marks it. */
  openSubscription(topicName: string, subscriptionName: string) {
    this.selectionService.select({
      id: `subscription-${topicName}-${subscriptionName}`, name: subscriptionName, type: 'subscription', icon: 'subscriptions',
      expandable: false, level: 2, data: { topicName } as SubscriptionNodeData
    });
  }

  private executePurge(type: 'active' | 'deadletter') {
    if (this.selection?.type === 'queue') {
      this.queueService.purgeMessages(this.selection.node.name, type).pipe(
        delay(500),
        takeUntilDestroyed(this.destroyRef)
      ).subscribe({
        next: () => {
          this.snackBar.open('Messages purged successfully', 'Close', { duration: 3000 });
          this.selectionService.refreshCurrentSelection();
          this.selectionService.refreshTree();
        },
        error: err => {
          this.snackBar.open(messageCallFailure(err, 'Failed to purge messages'), 'Close', { duration: 5000 });
        }
      });
    } else if (this.selection?.type === 'subscription' && this.subscription) {
      this.topicService.purgeMessages(this.subscription.topicName, this.selection.node.name, type).pipe(
        delay(500),
        takeUntilDestroyed(this.destroyRef)
      ).subscribe({
        next: () => {
          this.snackBar.open('Messages purged successfully', 'Close', { duration: 3000 });
          this.selectionService.refreshCurrentSelection();
          this.selectionService.refreshTree();
        },
        error: err => {
          this.snackBar.open(messageCallFailure(err, 'Failed to purge messages'), 'Close', { duration: 5000 });
        }
      });
    }
  }

  /** The counts just read for the entity shown: the panel shows them, and so does every other display of that entity. */
  onCountsRead(read: EntityCounts & { key: string }) {
    this.counts.put(read.key, read);

    const sel = this.selectionService.currentSelection;
    const entity = sel?.entity as { name?: string; topicName?: string } | undefined;
    if (entity?.name && read.key === EntityCountsService.key(entity.name, sel?.type === 'subscription' ? entity.topicName : null)) {
      this.liveActiveCount.set(read.activeMessageCount);
      this.liveDeadLetterCount.set(read.deadLetterMessageCount);
    }
  }

  // Tab navigation methods
  setSubscriptionTab(tab: 'description' | 'rules' | 'sessions') {
    this.activeSubscriptionTab.set(tab);
    if (tab === 'sessions') this.sessionsOpened.set(true);
  }

  setQueueTab(index: number) {
    this.queueTab.set(index);
    if (index === 1) this.sessionsOpened.set(true);
  }
}
