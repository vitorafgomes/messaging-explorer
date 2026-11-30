## [2026-11-27] record | Entities keeps the tree it read; queues in the bell
Coming back to Entities reads no broker when nothing changed, and the bell lists queues with dead-letter messages; see [[pages/history/web-app]].

## [2026-11-26] feature | Entities shows the entities of every open connection at the same time
Step 7 of several connections: one tree per block, hide and show remembered. [[pages/roadmap/several-connections]]

## [2026-11-26] feature | The tray marks every open connection and follows the app
The channel `connections-updated` gained its sender; `set-active-connection` is gone. [[pages/services/electron-shell/ipc-and-tray]]

## [2026-11-26] feature | A run's card and the messages dialog name their own connection
The last two places of step 5 that read the active connection. [[pages/roadmap/several-connections]]

## [2026-11-26] fix | What the review of several connections found: runs of other connections stopped, a bell click that could select on the wrong broker
Closing the active connection stops only its runs; a failed switch from the bell selects nothing. [[pages/invariants/bulk-operations-are-at-least-once]]

## [2026-11-26] feature | The bell and Monitoring see every open connection
Asked by the owner after trying two connections at once. [[pages/roadmap/several-connections]]

## [2026-11-26] feature | Entities draws one block for each open connection, one open at a time
Step 7 of several connections, in part. [[pages/roadmap/several-connections]]

## [2026-11-26] feature | Several connections can be open at once, from the Connections screen
Step 6 of several connections; the app works on one open connection at a time. [[pages/roadmap/several-connections]]

## [2026-11-26] feature | A selection carries its connection, and the entity panel acts on it
Step 5 of several connections, third part; a dialog hands its connection to what it starts. [[pages/services/web-app/how-the-rules-are-kept]]

## [2026-11-26] feature | A dialog keeps acting on the connection it was opened for
Step 5 of several connections, in part: the web app names the connection of a call; dialogs and automatic resubmit runs are bound. [[pages/services/web-app/how-the-rules-are-kept]]

## [2026-11-26] feature | Monitoring polls every open connection, each on its own
Step 4 of several connections; the API side of the plan is done. [[pages/services/api/monitoring]]

## [2026-11-26] feature | Capabilities and the list of what is open, per connection
Step 3 of several connections, two read-only routes. [[pages/roadmap/several-connections]]

## [2026-11-26] feature | A request names the connection it acts on
Step 2 of several connections: the header X-Connection-Id, the active one when absent, 409 and no broker when it is not open. [[pages/roadmap/several-connections]]

## [2026-11-26] feature | The API holds a registry of open providers in place of the static slot
Step 1 of several connections: connect still replaces, keepOthers adds, one can be closed by id, a provider in use is not disposed, shutdown closes all. [[pages/roadmap/several-connections]]

## [2026-11-26] decision | ADR 0010 accepted: several connections open at the same time
The owner answered yes to the four choices as proposed; building starts with the registry of open providers. [[pages/decisions/0010-several-connections-open-at-the-same-time]]

## [2026-11-26] plan | Several connections at once: the inventory and the order of building
What assumes one connected broker in the API and in the web app, eight steps, tests first; nothing built. [[pages/roadmap/several-connections]]

## [2026-11-25] decision | ADR 0010 proposed: several connections open at the same time
Every request names its connection; nothing is built. [[pages/decisions/0010-several-connections-open-at-the-same-time]]

## [2026-11-25] fix | Monitoring history: what an independent reading of the code found, fixed with a test each
No broker call before a purge, readings as differences per queue, hour totals per call, a delete that forgets the session. [[pages/services/api/history-readings]]

## [2026-11-25] design | The Entities artboard draws several connections open at the same time, not built
A state of `context/prototypes/web-app/Main.dc.html`: one block per connection with its environment and broker, an eye that hides or shows its entities without disconnecting. The API holds one provider today; it needs a decision record before any code.

## [2026-11-25] fix | Monitoring's Processed and What this app did read as the approved artboard again
The build had drifted: a Connection column, no Auto resubmit, no purge count. The artboard is the approved one; the filter names an automatic resubmit and counts what waited before a purge. [[pages/services/web-app/features-monitoring]]

## [2026-11-25] test | Monitoring's new sections have an end-to-end test, and the cards and the chart take the artboard's measures
The RabbitMQ end-to-end file reads the Processed cards, the chart and the table from the real API; the older Monitoring test waited less than one poll. [[pages/services/web-app/tests]]

## [2026-11-24] feature | Monitoring draws the last 24 hours per hour, from one count reading per poll
What the broker acknowledged and what this app did, on disk with the history on and in memory for the session with it off. [[pages/services/api/history-readings]]

## [2026-11-24] feature | Monitoring shows what was processed: counted by RabbitMQ, and done by this app
The acknowledged deliveries from the management statistics the poll already reads, null for a broker that does not count them, beside the totals of the app's own record. [[pages/services/api/monitoring]]

## [2026-11-24] feature | Monitoring shows what this app did: each resubmit, delete, move, purge and send, recorded by a filter
Names and numbers only, one row per run, kept for the session with the history off; no controller changed. [[pages/services/api/history]]

## [2026-11-24] feature | The Monitoring history: a setting off by default, a SQLite file with a bound, and its row in Settings
Three routes under api/history, pruned at start and hourly, deleted on request, when turned off and by Clear all data; nothing records into it yet. [[pages/services/api/history]]

## [2026-11-24] fix | The report of an automatic resubmit holds every resubmitted message, whole
Asked by the owner after three reports of the morning came out with counts only; the run now reads the bodies always. [[pages/services/web-app/bulk-automatic-resubmit-progress]]

## [2026-11-24] feature | The group Local test brokers of Settings calls the five routes
Add, start, stop and remove per broker, the license ticked by the user, Docker named once asked, Remove after a confirmation, polling only while a broker is under way; a failed broker is told added or not from the last operation sent. [[pages/services/web-app/features-settings-local-brokers]]

## [2026-11-23] feature | The backend of the local test brokers: docker compose behind five routes nothing calls yet
Two compose projects, one per broker, fixed arguments, the password generated and masked, the emulator refused without the stored license, the stop at quit; run by hand on Linux. [[pages/services/api/local-brokers]]

## [2026-11-23] feature | The groups of Settings open and close on their name and start closed
Updates, Data, MCP server and Developer, as Settings.dc.html draws them; the open ones are kept on this computer. [[pages/services/web-app/features-settings-and-folders]]

## [2026-11-23] decision | ADR 0009 proposes local test brokers in Docker, started from Settings
The API runs one fixed docker compose command for an Azure Service Bus emulator and a RabbitMQ, each added, started and stopped per broker from Settings; four choices wait for the owner. [[pages/decisions/0009-local-test-brokers-in-docker]]

## [2026-11-20] feature | The MCP server lists in pages, reads one message in full and gives structured content
The four lists answer { items, next } with limit and after, read_message reads a body in pieces of 8000 characters under the protection of a peek, an object answer is also structured content, and the level Read says bodies are read. [[pages/services/api/mcp-reading]]

## [2026-11-20] feature | The MCP server reads and changes the theme, Developer mode and the update channel, when the user allowed it
Two tools that hand the request to the app over its own list of requests, a fixed list of settings and values, no ask per change: the choice in Settings is the consent and the record shows it. [[pages/services/api/mcp-app-settings]]

## [2026-11-20] feature | The MCP server creates, changes and deletes queues, topics, subscriptions and rules, after the user allows it in the app
Twelve tools through the routes' own bodies, always asked, a typed name before a delete, refused by capability and by the name before anybody is asked. [[pages/services/api/mcp-administering-entities]]

## [2026-11-20] feature | The MCP server moves and removes messages, after the user allows it in the app
The level all, six tools through the routes' own bodies, always asked, a typed name before a delete or a purge. [[pages/services/api/mcp-moving-and-removing]]

## [2026-11-20] feature | The MCP server switches the active connection, after the user allows it in the app
connect_to on an offered connection, always asked, checked again after the allow, connected as the connect route does; the app follows the switch. [[pages/services/api/mcp-asking-and-sending]]

## [2026-11-20] feature | The MCP server sends, after the user allows it in the app
send_message and send_messages, the requests that wait for the user, production offered and asked about every read, a local test broker never asked. [[pages/services/api/mcp-asking-and-sending]]

## [2026-11-19] feature | The MCP server reads: /mcp behind its own token, offered connections only
Off by default, a foreign Origin refused, seven read-only tools on the active offered connection, the logs when allowed, every call recorded. [[pages/services/api/mcp-server]]

## [2026-11-19] integrate | ADR 0008 - An MCP server inside the local API

Proposed: the endpoint inside the API, a token of its own, connections offered one by one, and the user asked in the app before a change. Listed in the decisions index and linked from the plan after 2.5.0.

## [2026-11-19] integrate | After 2.5.0: the order of work on one branch

The plan of what is built after the 2.5.0 release, with the MCP server first as the owner asked, listed in the roadmap index.

## [2026-11-19] feature | Connections as a tree, notes that hide, a body of any AMQP kind, and three gaps of the Connections artboard
The list by client and environment; release notes that expand and hide; a value or sequence body is read; a refused credential is named, a client is deleted with its environments, an export is saved where the user chooses. [[pages/services/web-app/features-connections]]

## [2026-11-19] feature | Add Connection signs in first, then picks the client, the environment and the namespaces
The API reads Azure Resource Manager with a token kept in memory; Service Principal and Default credential leave the Add screen. [[pages/decisions/0007-read-azure-resource-manager-to-list-namespaces]]

## [2026-11-16] fix | RabbitMQ logs through the application and shows no invented date or Azure-only row
Eight console writes became log entries; the dates are not set; the panel leaves out rows the broker lacks. [[pages/history/core]]

## [2026-11-16] fix | A version the user picked is kept, and every display of a count agrees
The updater stands aside while a picked version runs; the bell and the list pages read the shared counts; one stale path of the messages dialog fixed. [[pages/roadmap/rabbitmq-and-service-bus-completion]]

## [2026-11-16] feature | Settings installs the version picked, after the user's agreement
Only a version of the list read, the connections file copied before a downgrade, the updater put back after. A real downgrade was not run yet. [[pages/services/electron-shell/updates-packaging-and-release]]

## [2026-11-16] fix | The Service Bus emulator shows no false count and offers no transfer dead-letter queue
The capabilities follow the connection; the Scheduled and Transfer dead-letter cards show only with messages. [[pages/services/core/azure-sub-queues]]

## [2026-11-16] fix | The body of an opened message is the first block of Message Details and as tall as the message
It sat under the fields and was squeezed by the pane. [[pages/history/web-app]]

## [2026-11-16] feature | A RabbitMQ queue under its exchange is one row, named without the exchange
One row for each bound queue instead of one for each routing key; the keys and the broker's name are in the tooltip. [[pages/services/web-app/providers-and-shared]]

## [2026-11-16] feature | Settings lists the versions of the channel and shows the notes of the one picked
Read by the main process from the release page at a fixed address; nothing installs from the list yet. [[pages/services/electron-shell/updates-packaging-and-release]], [[pages/services/web-app/features-settings-and-folders]]

## [2026-11-16] docs | The Settings and Monitoring artboards draw the version picker, the Monitoring history and the processed totals
The drawing the owner approved, each new part marked as not built. [[pages/roadmap/settings-data-and-updates]]

## [2026-11-16] feature | A RabbitMQ queue bound to an exchange is listed once, under the exchange
The tree leaves it out of Queues; a queue with no binding stays there. [[pages/services/web-app/providers-and-shared]]

## [2026-11-16] chore | The local RabbitMQ holds one set per tutorial scenario, with sample messages
Seven queues, three exchanges and a stream beside what was there, and a script that publishes to each. [[pages/runbooks/local-brokers]]

## [2026-11-16] fix | RabbitMQ: a stream is never asked for a receive or a purge, and a search is refused, not empty
Both closed the whole connection; the search answered no results without searching. [[pages/services/core/rabbitmq-and-legacy]], [[pages/services/api/cancellation-and-errors]]

## [2026-11-16] integrate | Settings: a version picker in Updates and a Monitoring history in Data
The plan for the two, after the owner approved the drawing: seven lanes and six open decisions. [[pages/roadmap/settings-data-and-updates]]

## [2026-11-16] fix | A possible duplicate is a flag on the failure, and the single resubmit no longer returns in silence
Both providers set the flag, the API answers it and the web app reads it; an original the single resubmit could not remove is reported. [[pages/invariants/bulk-operations-are-at-least-once]], [[pages/services/web-app/bulk-operations]]

## [2026-11-16] fix | The count beside an entity in the tree follows the panel and the messages dialog in real time
One signal per entity, written by the poller and the dialog; a queue is polled too. [[pages/services/web-app/features-entities-panel-and-definitions]]

## [2026-11-16] fix | A RabbitMQ send is confirmed, and a refused peek says why
A send no queue receives fails instead of being dropped; a stream is refused before the broker is asked. [[pages/services/core/rabbitmq-and-legacy]], [[pages/services/api/cancellation-and-errors]]

## [2026-11-16] feature | RabbitMQ offers Delete, Move and Edit & Resubmit, as Azure Service Bus does
The buttons follow one capability and the position rules another; a delete or a move by position unticks and reads again after a cancel or a failed call. [[pages/services/web-app/bulk-operations]], [[pages/services/web-app/providers-and-shared]]

## [2026-11-16] fix | RabbitMQ bulk delete and move send first and remove after
Both run on the resubmit's path over AMQP; nothing is consumed before it is safe elsewhere, and the token stops the batch. [[pages/services/core/rabbitmq-and-legacy]], [[pages/invariants/bulk-operations-are-at-least-once]]

## [2026-11-16] fix | A peek the broker did not answer says so, on the API and on the screen
The Azure provider answers a neutral read failure, the six peek routes a 502 with a fixed sentence, the dialog that sentence. [[pages/services/core/azure-sub-queues]], [[pages/services/api/cancellation-and-errors]], [[pages/services/web-app/features-messages-and-sessions]]

## [2026-11-16] integrate | RabbitMQ and Azure Service Bus: what is left to call both complete
Ten phases in order, and two findings written on the follow-ups page: a subscription's transfer dead-letter tab fails to load, and the reload after a cancelled RabbitMQ resubmit. [[pages/roadmap/rabbitmq-and-service-bus-completion]], [[pages/roadmap/followups]]

## [2026-11-16] fix | A RabbitMQ resubmit never sends a stale position again, and a close that throws is a possible duplicate
After a cancel or a failed call the rows are unticked and the list is read again; no Retry by position. [[pages/services/core/rabbitmq-and-legacy]], [[pages/services/web-app/bulk-operations]]

## [2026-11-15] chore | A pull request description fills every section of the template
The template gained what was asked, done, not done, the tests and the risk; the safety boxes stay. `.github/PULL_REQUEST_TEMPLATE.md`, `CLAUDE.md`.

## [2026-11-15] feature | RabbitMQ resubmit sends first and removes after
Resubmit of chosen dead-letter messages and the automatic resubmit are offered on RabbitMQ again. [[pages/services/core/rabbitmq-and-legacy]]

## [2026-11-15] fix | Counts stayed stale after an automatic resubmit from the messages dialog
Tabs, panel, tree and bell now read the broker again. [[pages/services/web-app/bulk-automatic-resubmit]]

## [2026-11-15] feature | A row under a RabbitMQ exchange is a binding, not a second copy of the queue
The owner read the bound queue as listed twice. [[pages/services/web-app/providers-and-shared]]

## [2026-11-15] feature | Pattern labels on RabbitMQ exchanges and queues
The detector's result reaches the tree; it was lost to a name-versus-number enum. [[pages/services/web-app/providers-and-shared]]

## [2026-11-15] feature | The tree speaks RabbitMQ on a RabbitMQ connection
Exchanges and bindings with their routing keys instead of topics and subscriptions. [[pages/services/web-app/providers-and-shared]]
## [2026-11-15] fix | RabbitMQ peek numbers each message by its position
Found in the hand test: ticking one message ticked them all. [[pages/services/core/rabbitmq-and-legacy]]

## [2026-11-15] fix | The entity form says every field error where it can be read
Found in the hand test: a lock duration of 5 hours showed a cut message. [[pages/services/web-app/features-entities-main]]

## [2026-11-15] fix | RabbitMQ: empty properties, a missing dead-letter queue and a closed channel
Found in the hand test: opening orders.audit failed and broke the connection. [[pages/services/core/rabbitmq-and-legacy]]
## [2026-11-15] fix | Test of a stored connection tests with the stored secret
The Edit dialog sent the mask and no id; the test route tested `***`. [[pages/services/api/connections-and-secrets]]

## [2026-11-15] fix | A topic opened in the tree reads its subscriptions on demand
Found in the hand test against the emulator, whose counts are always zero. [[pages/services/web-app/features-entities-main]]

## [2026-11-15] decision | ADR 0006: choose the version to install, per channel
Proposed after the owner tested v2.4.5-beta.1: Stable claimed a beta as newest, and no version could be picked. [[pages/decisions/0006-choose-the-version-to-install]]

## [2026-11-15] feature | Manage Groups and the automatic resubmit as drawn
Every dialog takes the artboards' 20 px title and surface container. [[pages/services/web-app/features-connections]]

## [2026-11-15] feature | No broker screen without a connection; Connections dialogs as drawn
The guard reads the status again before it sends the user back. [[pages/services/web-app/features-connections]]

## [2026-11-15] feature | The connection list shows the target of a connection string connection
The host is read from the endpoint, never the key. [[pages/services/api/connections-and-secrets]]

## [2026-11-15] fix | Connections list names its brokers; topics open and close in the tree
The provider type was numeric in the app and a name on the wire. [[pages/services/web-app/features-entities-main]]

## [2026-11-14] feature | Azure Monitor metrics and status markers in the tree
Metrics need an Entra ID sign-in and the namespace's resource ID; nothing is made up on a failure. [[pages/services/api/monitoring]]

## [2026-11-14] feature | Scheduled messages of a topic are cancelled by sequence number
A scheduled send answers its number so it can be cancelled later. [[pages/services/core/azure-sub-queues]]

## [2026-11-14] feature | Binary bodies and single-message actions on Azure
No byte of a body is replaced; one message is dead-lettered or deferred by a bounded scan. [[pages/services/core/azure-single-message-actions]]

## [2026-11-14] feature | Deferred messages and paging past 1000 on Azure
A deferred message is handled by its sequence number; the active peek takes a position. [[pages/services/core/azure-deferred]]

## [2026-11-14] fix | Bulk operations no longer lose a message silently into duplicate detection or a delivery limit
The single resubmit runs the same check as the batch, the Manage text, the opt-in new message id in every dialog, and the results dialog's unselected-message lines. [[pages/services/core/azure-bulk-operations]], [[pages/services/core/azure-bulk-safety-checks]], [[pages/services/web-app/bulk-new-message-id]].

## [2026-11-14] audit | The prototype counted again: 765 of 802
After lanes L17 to L21; what is left and what cannot be built in [[pages/roadmap/prototype-coverage-2026-11-14]].

## [2026-11-14] audit | The prototype counted row by row: 548 of 670
What is left, by kind, in [[pages/roadmap/prototype-coverage-2026-11-14]].

## [2026-11-14] chore | Bootstrap, Font Awesome and ng-bootstrap removed; a lint keeps them out
The styles bundle went from 528.85 kB to 35.67 kB; the dead message body editor is deleted. [[pages/roadmap/ui-material-migration]].

## [2026-11-14] feat | The environment on the toolbar and in every dialog; the topic read with status and rule count
The environment line says the client as the artboards draw it; the Azure topic read counts rules bounded at 200, eight at once; a subscription has no size on Azure. [[pages/services/web-app/providers-and-shared]], [[pages/services/core/azure-provider]].

## [2026-11-14] feat | The add and edit connection dialog as the Connections artboard draws it
Authentication as a radio group with Default credential, a masked connection string, the plain-text notice, no prefilled RabbitMQ password. [[pages/services/web-app/features-connections]].

## [2026-11-14] chore | The tracked entity-details backup file is deleted
Nothing imported it; the follow-up and the known gap that recorded it are closed. [[pages/roadmap/followups]].

## [2026-11-14] test | End-to-end: resubmit, delete of a selection and purge, and a nightly run
The three Phase 0 flows are written; purge runs on RabbitMQ because the emulator counts zero. [[pages/conventions/testing]].

## [2026-11-14] feat | Connections, lane L5: Production mark, Last used, TLS, Stored and Replace, import preview
A dry-run import route that writes nothing and carries no secret; an edit keeps every secret it does not replace. [[pages/services/api/connections-and-secrets]].

## [2026-11-14] feat | The toolbar as drawn, and every purge and delete confirmed by the typed name
Three nav links, the broker as text, three icon buttons; the acknowledgement checkbox is gone from the confirmation dialog. [[pages/services/web-app/stack-and-bootstrap]].

## [2026-11-14] feat | Show in folder and the real path of the data file
Two shell channels with no argument, `get-data-file` and `show-data-file`; Settings shows the path and says why a show fails. [[pages/services/electron-shell/ipc-and-tray]].

## [2026-11-14] feat | The entities screen, EntityAdmin and Rules brought to their artboards
Main 49 of 88, Rules 25 of 60, EntityAdmin 9 of 61; delete of an entity and a queue's dead-letter purge go through the acknowledged confirmation. [[pages/services/web-app/features-entities-main]].

## [2026-11-14] feat | Monitoring and the auto resubmit dialog brought to their artboards
Monitoring 37 of 73 rows, AutoResubmit 28 of 52; the run service is unchanged; two drawn sentences left out because they would be false. [[pages/services/web-app/features-monitoring]], [[pages/services/web-app/bulk-automatic-resubmit]].

## [2026-11-14] feat | Send dialog, lane L9: three columns, templates asked on the dialog
No browser prompt or confirm is left in the send dialog; the send itself is unchanged. [[pages/services/web-app/features-messages-and-sessions]].

## [2026-11-14] feat | Bulk dialogs, lane L8: Delete {count} last and apart, a results table with the duplicate as a chip
The selection bar follows the artboard's order; the results name what Retry takes; what is retried is unchanged. [[pages/services/web-app/bulk-operations]].

## [2026-11-14] feat | Messages dialog, lane L7: load errors on screen, header Send and Close, detail reason and copy
A failed first load is an error or a disabled panel with no message shown; a failed refresh keeps the list and the selection. [[pages/services/web-app/features-messages-and-sessions]].

## [2026-11-14] feat | Connections, lane L4: connect errors on screen, app confirmations, sign-in line
A failed connect is an error with Retry and Edit; deleting a connection or a group asks in the shared confirmation, which now carries facts and a notice, and the active connection is disconnected before it is deleted. [[pages/services/web-app/features-settings-and-folders]].

## [2026-11-14] feat | Settings, lane L2b: the bug report preview and the clear dialog
The bug report previews the issue body exactly as it is posted and says the issue is public; the clear dialog names clients and environments apart and offers an export first. The artboard's "no namespace" caption is left out because a caught error can carry an entity path. [[pages/services/web-app/features-settings-and-folders]].

## [2026-11-14] feat | Settings, lane L2a: Appearance, last check, release notes, status tokens
The Settings screen gains Appearance with System, the time of the last check, release notes shown as text, the status tokens in styles.scss, Move connections and the About links; the bug report and clear dialog rows stay for L2b. [[pages/services/web-app/features-settings-and-folders]], [[pages/history/web-app]].

## [2026-11-14] decision | Status colours are custom tokens
The owner chose custom warning and success tokens over icons on the existing colours: five `--app-*` properties per theme in `web-app/src/styles.scss`, with the artboards' values, recorded in [[pages/roadmap/ui-material-migration]] Decisions; they are the first step of lane L2.

## [2026-11-14] plan | What the prototype still draws, in lanes
The status strips of the eleven artboards, checked against the code, became Phase 5 of [[pages/roadmap/ui-material-migration]]: owner decisions first, then seventeen lanes, one screen per pull request, each with its risk class and lenses. The sessions of a queue and the session state write are built; the Monitoring strip that says planned is stale.
## [2026-11-14] chore | The graphify code graph is kept fresh at every session start
The owner asked for graphify to start with each session. `.claude/hooks/session-start-graph.sh` rebuilds the graph of the checkout in the background when it is missing, not built from HEAD or older than a source file, one rebuild at a time, and tells the session whether to trust it yet; it is silent where graphify is not installed, so CI and contributors are unaffected. Case matrix with thirteen cases, each guard proven by a mutation; the review confirmed one finding (an unwritable checkout was told a rebuild ran), fixed. Pages updated: conventions/hooks-and-checks, conventions/tooling.
## [2026-11-13] feat | An update downloads and installs on its own where the package can replace itself
The owner asked that updates happen automatically. configureAutoUpdate in shell-helpers.js turns autoDownload and autoInstallOnAppQuit on for the Windows installer and the AppImage and off where selfUpdateBlocker names a reason (macOS unsigned, the portable exe, the deb), which also stops an install on quit there; a download the shell started is reported as a download when it fails; the blocked panel links the release of the new version. A beta already downloaded still installs on the next quit after a switch back to Stable, as Settings now says; README and the site describe the automatic download. The follow-up on install on quit is closed. Pages updated: electron-shell/updates-packaging-and-release, electron-shell/tests, web-app/features-settings-and-folders, history/product, roadmap/followups.

## [2026-11-13] chore | Service pages split into maps and topic pages; an index per area
The four service pages (36k to 108k characters) are now maps, each listing its topic pages under `pages/services/<project>/` with when to read each, a `how-the-rules-are-kept` page per project and the old header notes in `pages/history/<project>.md`; text moved whole. `index.md` lists the areas and each area has its own index; templates `_service.md` (the map), `_service-topic.md` and `_project-rules.md`; the rules files point at topic pages; [[pages/conventions/tooling]] describes the current pipeline and its hooks and scripts moved to [[pages/conventions/hooks-and-checks]]. The size check is blocking in CI, with three debts left in the baseline.
## [2026-11-13] chore | A release runs by hand from main and needs no version commit
The owner asked for releases run by hand from main: Run workflow on main computes the version from the conventional commits since the last vX.Y.Z tag (tools/release/next-version.sh and its case matrix), stamps it into web-app/package.json in each build, and the publish job creates the tag and the release on the built commit while every other job has a read-only token; a beta is X.Y.Z-beta.N, so electron-builder still writes beta*.yml for the Beta channel; checksums per system. A pushed v* tag still releases. verify-version and softprops/action-gh-release are gone; CHANGELOG.md stops at 2.4.4. Only latest and beta versions are accepted. Pages updated: services/electron-shell/updates-packaging-and-release, architecture/project-map, history/product, conventions/tooling, conventions/hooks-and-checks.

## [2026-11-12] integrate | Next version: Azure Event Hubs and Azure Event Grid, surveyed
The owner decided the next version adds Event Hubs and Event Grid, presented with Service Bus as one Microsoft Azure family. [[pages/roadmap/azure-event-hubs-and-event-grid]] has the survey: one sign-in that discovers the three products, one provider per product behind a small shared contract (an ADR first), fourteen items with the current SDK members and their sources, and the testing gap: the Event Hubs data plane has an emulator, Event Grid and every management call have none. It also found that the metrics package the code uses is deprecated upstream.

## [2026-11-13] chore | The harness sized by risk, rules per part, tests in a container
`explorer-pipeline` now chooses one of three sizes of process from what a change touches, with its tables in `reference/` and the proof of [[pages/decisions/0005-cite-code-by-name-and-prove-in-proportion-to-risk]]; the session implements a change confined to one project. `CLAUDE.md` imports a new `AGENTS.md` (commands, then the rules) and no longer imports `context/CLAUDE.md`, which loads when a file under `context/` is opened. Six rules files under `.claude/rules/` load with the part of the project a file belongs to. New hooks `pre-test-in-docker` and `agent-read-only-bash`; `post-edit-rule-b` and `post-edit-oracle-note` became `post-edit-test-reminder` and `post-edit-build-rules-note`; the git guard also asks before commands that discard work. New scripts `in-docker.sh`, `check-hidden-text.sh`, `token-usage.sh`, `check-doc-sizes.sh`, `claude-session.sh`, `try-harness.sh`, and the `explorer-meter` agent. [[pages/conventions/tooling]].

## [2026-11-13] decision | Code is cited by name; proof in proportion to the risk
The owner found delivery as slow as a person's. Measured: line-number citations re-pointed on every edit and every merge conflict of the day; a mutation proof and the full suites on every change, layout included; four or five lanes overloading the machine. The 1,844 citations are now `path#Member`, the checker refuses line numbers, and the pipeline spends mutation proofs, the integration and end-to-end suites and review rounds where a message, a secret or the API boundary is at risk. [[pages/decisions/0005-cite-code-by-name-and-prove-in-proportion-to-risk]].

## [2026-11-13] feat | Automatic dead-letter resubmit for a queue of 700,000, as a run of the app
The run now belongs to the app: it continues past a refused send, never resends a possible duplicate, reads at most the messages present when it started and leaves alone any it resubmitted that came back, pauses, stops (aborting the request in flight), keeps running with its dialog closed, stops before a connection change and ends with a report that can be saved. It reads the dead-letter queue from a position and without bodies. A message the server cannot find is waited for and tried once more, never passed by. Fixed on the way: a send that failed in a resubmit or a move was reported as not found, which a retry would have duplicated. The server's scan reaches only a few hundred messages past the head on the emulator; that limit and its owner decision are in [[pages/roadmap/followups]]. [[pages/invariants/bulk-operations-are-at-least-once]].

## [2026-11-13] test | End-to-end tests: the app seen in a browser for the first time
Phase 0 of the UI migration is built: Playwright drives the built app in Chromium against the real API and brokers started per run in containers (RabbitMQ, and the Azure Service Bus emulator behind a proxy), with a per-run key and data folder. Fifteen tests cover connecting, opening a queue and a subscription, peeking, sending, and the Connections, Queues, Topics and Monitoring screens, with 46 screenshots in both themes; three known defects are pinned as expected failures. They found four more, recorded in [[pages/roadmap/followups]]. [[pages/conventions/testing]].
## [2026-11-13] feat | Export and import the definitions of a namespace
Item 4 of the Azure Service Bus administration is built: Export writes every queue, topic, subscription and rule with its configuration into one versioned document, with no secret in it; Import checks the whole document as untrusted input, answers a dry run (would create, exists, differs with the fields) and creates only what does not exist, never updating or deleting, after the namespace is typed. A failed create is reported and the others still run. [[pages/roadmap/azure-service-bus-administration]], [[pages/services/api]].
## [2026-11-13] decision | The documentation folder is named context
The owner asked for `vault/` to be named `context/`. The folder, the citation checker (`scripts/check-context-refs.sh`) and every pointer to them in `CLAUDE.md`, `AGENTS.md`, the README, the harness and CI moved; entries above this one keep the old path as written. [[pages/decisions/0004-the-in-repo-documentation-folder-is-named-context]].
## [2026-11-13] chore | Private names cannot enter the repository
The owner asked to guarantee that no name of another project or employer ever appears here. A search of the tree, every branch and tag, every commit and diff in the history, the issues, the pull requests and the release notes found none. `scripts/check-private-names.sh` now keeps it so: a required check fails a push or a pull request whose files, title, body or commit messages carry one, and the names themselves live only in a secret and a local file, never in the repository. [[pages/conventions/tooling]].

## [2026-11-13] feat | Sessions: a list that locks nothing, one session opened, a guarded state write
Listing sessions used to accept and lock each one in turn, taking them from the real consumers. It is now a bounded peek grouped by session id; a test on the emulator showed that a plain receiver peeks a session entity and locks none. Only opening one session accepts it, for at most five seconds. The state editor shows the old state beside the new, and the write carries the state as read, so a state changed meanwhile is refused. Queues gained the Sessions tab. [[pages/roadmap/azure-service-bus-administration]] item 6, [[pages/services/api]].

## [2026-11-13] feat | Counts of every entity on one screen
Item 5 of the Azure Service Bus administration is built: the monitoring screen has an All entities table that sorts, filters, marks rows above a dead-letter threshold the user sets and opens the entity, with a refresh per row. The poll interval became a setting with a 30 second floor, a tick is skipped while the previous poll runs, subscription reads are at most four at once, and a failed poll is shown as failed instead of as an empty namespace. The transfer dead-letter count is now counted; a subscription's scheduled count is shown as not counted. [[pages/roadmap/azure-service-bus-administration]], [[pages/services/api]].
## [2026-11-13] test | No secret reaches a log on a failed connection test or connect
A log line on the failed connection test passes the exception to the logger, and its own comment warned that SDK exceptions can carry a connection string. Tests now drive every failing test and connect path with sentinel secrets (a shared access key, a client secret, a RabbitMQ password) and search everything the logger and the console received: nothing leaked, so no code changed and the tests stay as a lock. The service principal's token request is checked by hand only. [[pages/invariants/secrets-masked-at-the-api-boundary]].
## [2026-11-13] feat | The window keeps its native frame and shows no menu bar
The first item of the prototype is built. Windows and Linux have no application menu; macOS keeps only the application, Edit and Window menus, with the native title bar, so the window buttons no longer sit on the toolbar and the window drags. The navigation moved into the toolbar, which also opens Queues, Topics and Monitoring in the desktop app for the first time. F11 and the development-only developer tools are handled by the shell; three IPC channels and the generic preload listener that lost their senders are gone. Nothing was seen on a Mac. [[pages/services/electron-shell]], [[pages/roadmap/ui-review-2026-11]].

## [2026-11-13] fix | The open audit issues, triaged against the code and fixed where real
Twenty-four issues from an automated audit were read against the code as it is now. Twelve were real and are fixed, each with a test that failed first: an unreadable legacy file no longer leads to deleting it, a failed tree load says so instead of showing an empty namespace, an exported CSV cell cannot start a formula, a send retry carries only what the form holds, an unexpected resubmit error ends as a failure. Four were already fixed, three were not defects, and five wait for the owner in [[pages/roadmap/followups]].

## [2026-11-12] integrate | RabbitMQ: the eight tutorial scenarios, surveyed, with a test plan
The owner named the official tutorials as the ways RabbitMQ is used, queues one to six and streams one and two, and required tests for each. [[pages/roadmap/rabbitmq-messaging-scenarios]] says what each builds, what the app shows today and how to represent it, with 61 tests planned: 34 expected to pass, 16 pinning a defect, 11 arriving with their feature. Found on the way: the pattern badge never renders; a queue bound with several keys shows as several subscriptions of one name; opening messages on a stream or on another connection's exclusive queue closes the provider's connection. Streams are read by position without removing, the same model Event Hubs needs, so one decision covers both.

## [2026-11-12] integrate | The prototype redrawn as a design canvas, one artboard per screen
The owner found the single-file prototype not good enough and asked for the pattern of his other desktop app. `vault/prototypes/web-app/` now also holds eleven artboards and their `canvas.json`: each with both themes, a switch for every state and a strip saying whether the screen is built. One draws the automatic dead-letter resubmit on a queue of 700,000 messages, as it is today and as proposed. The earlier drawing stays until every board is ported; the RabbitMQ and next-version pages are still empty.

## [2026-11-12] integrate | Local brokers in Docker for trying the app by hand
`dev/brokers/` starts RabbitMQ and the Azure Service Bus emulator with sample entities, on loopback. A small proxy puts the emulator's messaging and management ports behind one, so the app connects with a single connection string. Checked through the packaged API on both brokers. [[pages/runbooks/local-brokers]].
## [2026-11-12] feat | Transfer dead-letter queue, cancel of scheduled messages, a clear answer for a disabled entity
A sub-queue is now a value (active, dead-letter, transfer dead-letter) on every message operation, and the transfer dead-letter queue of a queue or a subscription can be peeked, searched, cleaned up and resubmitted, with a third tab in the messages dialog; scheduled messages on a queue can be cancelled, up to 500 at a time, and each message shows its state: steps F4, 7 and 8 of [[pages/roadmap/azure-service-bus-administration]]. A disabled entity answers 409 with a fixed text on every message route where it answered the constant 500, and midway through a bulk operation the rest is reported per message and never retried; [[pages/invariants/bulk-operations-are-at-least-once]] now covers the cancel and states what that answer guarantees. The peek no longer stops at the first short batch, so the entry of [[pages/roadmap/code-audit-2026-11]] is closed, and a peek and a search stop with the request. [[pages/services/core]], [[pages/services/api]], [[pages/services/web-app]] and [[pages/conventions/testing]] carry the detail and the emulator's limits, [[pages/roadmap/followups]] the new gaps, and [[pages/roadmap/product-backlog]] the owner's wishes for the automatic resubmit.

## [2026-11-12] integrate | The window keeps the native frame and shows no menu bar
The owner asked for the window pattern of his other desktop app: no File, Edit, View, Window or Help row. Boards `#mac` and `#win` of the prototype are redrawn: the native title bar on macOS, so the window buttons need no room in the page and the window drags by the title bar; no application menu on Windows and Linux; on macOS only the application, Edit and Window menus of the system bar, which copy and paste need. What the menu held moves into the app. [[pages/roadmap/ui-review-2026-11]] carries the changed fixes.

## [2026-11-12] feat | Create, edit and change the status of queues, topics and subscriptions
The API takes configuration on create and gains a `PATCH` per entity kind; the Azure provider changes only what is sent, checks its own limits before calling the broker and never lets the broker's text reach a response. The app has a form dialog for create and edit, a review of the changes, and a status change that asks for the entity's name. All of it is behind a new capability that RabbitMQ declares false. Checked end to end against the local emulator. The update is last write wins, which the earlier survey had wrong. [[pages/roadmap/azure-service-bus-administration]], [[pages/roadmap/followups]].
## [2026-11-12] feat | The rules of a subscription can be listed, added, replaced and deleted
Four routes and a typed rule: SQL, correlation with typed application properties, true and false, with an optional action. The Azure provider validates before calling the broker and a refused rule answers a fixed text. The app has a rules table with add, edit and delete; deleting the last rule asks for its name, and a list that failed to load never looks like no rule. Fixed with it: the default rule read as a SQL filter, and a subscription created with an invalid filter was left with no rule. Checked end to end against the local emulator. [[pages/roadmap/azure-service-bus-administration]].

## [2026-11-12] fix | Queue details show the queue's real configuration; a message says its state and size
`GetQueueAsync` read only the runtime properties, so the queue panel showed zeros where a subscription showed real values. It now reads configuration and runtime in parallel, two calls, and carries status, forward targets, auto delete, duplicate detection, batched operations, user metadata, max message size and the transfer dead-letter count. `MessageInfo` and `IMessage` gain the state (active, deferred, scheduled) and the body size in bytes. The pinned defect test became a test of the correct behaviour. [[pages/roadmap/code-audit-2026-11]], [[pages/services/core]].
## [2026-11-12] integrate | UI review and the prototype of every screen
The owner recalled a report of layout problems on macOS and asked for a specialist to prototype everything. `vault/prototypes/web-app/` now holds 38 artboards with 47 screenshots: every screen and dialog, the window on each platform, and seven proposed screens for [[pages/roadmap/azure-service-bus-administration]]. [[pages/roadmap/ui-review-2026-11]] has the findings. The likely macOS report: the window asks for a hidden title bar and the page reserves no room for the window buttons and declares no drag region, so the buttons sit on the title and the window cannot be moved; there is also no Edit menu, so paste by keyboard may not work. None of it was reproduced on a Mac.

## [2026-11-12] integrate | Azure Service Bus administration: the survey of what to build
The owner asked what Paolo Salvatori's Service Bus Explorer has that this product lacks, then for the full list of work. Two surveys of the code produced [[pages/roadmap/azure-service-bus-administration]]: five foundations and twelve items, each with what exists, what to build in the provider, the API and the app, the member of the current SDK it calls, its cost and its risk. The surveys also found that no screen creates or deletes an entity, that the topic form saves nothing, that the metrics dashboard draws random numbers and that no capability flag hides anything. [[pages/roadmap/product-backlog]] carries the entries.

## [2026-11-12] fix | Panels show only what is real, and the broker's capabilities reach the app
The topic panel was a form that saved nothing: it is read-only text now. The metrics dashboard that drew random numbers is gone. `ProviderService` follows the active connection, and sessions, scheduling and the dead-letter side are hidden where the broker's capabilities say no. The queue panel shows status, dates, forward targets, auto delete, duplicate detection and metadata; durations of days no longer read as one minute; a value the API did not send reads "Not set". [[pages/services/web-app]], [[pages/roadmap/code-audit-2026-11]].
## [2026-11-12] release | 2.4.0 published
Tag `v2.4.0` ran the gated release workflow for the first time: CI on the tagged commit, the tag checked against the package version, the builds for Linux, Windows and macOS, and a public release with the update metadata and the block maps. [[pages/history/product]] has the line.

## [2026-11-12] chore | Dependencies moved to the newest version inside their majors
npm: lockfile only, Angular 21.2.26, Material 21.2.14, Electron 41.10.7, electron-updater 6.8.11, electron-builder 26.18.1; `npm audit` fell from 79 advisories to 25 and from 20 to 2 in shipped packages. .NET: Azure.Identity 1.21.0, Azure.Messaging.ServiceBus 7.21.0, Azure.Monitor.Query 1.7.1, Microsoft.Extensions 10.0.15, the test stack; Moq stays at 4.20.70 and RabbitMQ.Client at 6.8.1. Every suite passed with the same counts before and after. What needs a major is on [[pages/roadmap/followups]].

## [2026-11-12] fix | The Beta update channel finds beta releases, and releases carry block maps
A stable build on the Beta channel asked the latest stable release for `beta.yml` and failed on every check, because the updater only looks at prereleases when told to; the channel is now applied through one helper that also turns off the downgrade the library's setter turns on. The release job uploads `beta*.yml` and the `.blockmap` files, and a test reads the workflow and fails when either stops being uploaded. Details on [[pages/services/electron-shell]]; what is still open on [[pages/roadmap/followups]].

## [2026-11-12] integrate | The owner's notes: product history, the Azure authentication decision, the feature backlog
With the owner's word, three pages were written from his private notes of April to July 2026, in English and checked against today's code. [[pages/history/product]] tells what the repository cannot: the private line to 3.0.0, the squashed public relaunch as 1.0.0, why 2.3.0 followed, and decisions that still hold, among them unsigned macOS builds by choice and connection tabs deferred. [[pages/decisions/0003-azure-authentication-strategy]] is the decision of 2026-04-19 with its state: the five credentials exist, resource discovery does not. [[pages/roadmap/product-backlog]] lists the features asked for and not built. Security audits, session logs and plans were left private.

## [2026-11-12] fix | The web app no longer acts on more, or on something else, than the user selected
The entity selection is cleared whenever the connection changes, and a late response cannot overwrite a newer selection. A delete asks for the whole entity only when the selection equals the entity's count and no filter is active; the stored "all selected" flag is gone and a change of filter clears the selection. Retry and the continuous resubmit never resend a possible duplicate, which the results dialog now labels as such. The purge confirmation names the entity, its topic, the connection and the count, and requires the acknowledgement. A shortcut does nothing under another dialog. Web tests 540 to 564. Left open: the API has no field for a possible duplicate, so the web app matches the text. [[pages/services/web-app]], [[pages/roadmap/code-audit-2026-11]]

## [2026-11-12] test | The Azure provider against the Service Bus emulator in a container
The integration project gained the emulator 2.0.1 with its SQL container: 32 tests, 59 with the RabbitMQ ones, about 95 seconds. Eleven of fourteen audit entries reproduced, among them both message-loss ones (a resubmit into duplicate detection reports success and the message is gone; a selective delete on an active queue dead-letters the unselected messages) and the owner's question: a queue's details come back as zeros while a subscription with the same settings shows the real ones. The session-list entry did not reproduce on the emulator and stays as plausible. The emulator serves messages and management on two ports, so one connection string cannot reach both: every test holds two providers, and purge and delete-all cannot run there. What it cannot do is listed on [[pages/conventions/testing]]. No production code changed. [[pages/roadmap/code-audit-2026-11]]

## [2026-11-12] test | The RabbitMQ provider against a real broker in a container
`src/ServiceBusExplorer.IntegrationTests` starts RabbitMQ 4.3.7 with the management plugin through Testcontainers and runs 27 tests in about eight seconds: ten of what works and sixteen `Defect_` tests of today's behaviour. Fifteen entries of the audit reproduced and none was refuted; the `user_id` entry went from plausible to confirmed. One thing nobody had read: a message published with no properties comes back from the management API as `"properties": []`, the parse throws, and the bulk delete has already consumed every message up to the highest position. The fixture refuses a host that is not loopback, and without Docker the run fails, it does not skip. No production code changed. [[pages/conventions/testing]], [[pages/roadmap/code-audit-2026-11]]

## [2026-11-12] integrate | A UI prototype, kept in the repo
`vault/prototypes/web-app/index.html` draws the target layout as five artboards in one self-contained file, light and dark: a queue and a subscription on the same panel, the purge confirmation that names what it destroys, the messages list with an exact selection count and a per-message result, and the three states. Screenshots and a README sit beside it so it is visible on the repository page. The prototype is the spec: a change to a screen updates its artboard. [[pages/conventions/ui]], [[pages/roadmap/ui-material-migration]]

## [2026-11-12] integrate | The user interface convention and the Material initiative
The web app is half on Bootstrap and half on Angular Material: 99 Bootstrap buttons against 43 Material ones, 208 Font Awesome icons against 47 `mat-icon`, and the entity screens coloured by about 560 Bootstrap variables against one Material token. [[pages/conventions/ui]] states the twelve rules a screen follows from now on, and the pipeline skill points at it for any change to a screen. [[pages/roadmap/ui-material-migration]] orders the work: end-to-end tests with screenshots first, so layout is judged by looking; then a queue panel equal to the subscription's, safer destructive actions, Material screen by screen, and Bootstrap removed.

## [2026-11-12] fix | Entity names are encoded in every API path
Names of queues, topics, subscriptions and sessions went into URLs raw, so purging a queue named `orders#1` deleted the queue `orders`, and deleting a queue named `a/messages` purged the queue `a`. In the web app every value now goes through one tagged-template helper that encodes it once and throws on a missing value. On the server a resource filter decodes each name once from the raw request, because Kestrel leaves `%2F` encoded and decodes `%25`, so the routed value alone cannot tell `a%2Fb` from `a%252Fb`. Api tests 28 to 49 on a real Kestrel, web tests 519 to 540. One gap recorded: a name that is exactly `.` or `..`. [[pages/services/web-app]], [[pages/services/api]]

## [2026-11-12] integrate | ADR 0002 and the tests-of-everything initiative
The owner asked for tests of everything, with Docker where needed. ADR 0002 allows integration tests of the providers against RabbitMQ and the Azure Service Bus emulator in containers the run starts, in a third test project outside the fast gate, and keeps the rule that no test talks to a broker it did not start. A known defect is pinned by a `Defect_` test of today's behaviour, which the fix rewrites. The initiative has four phases: providers, controllers, the web app where it acts on messages, the packaged app. [[pages/decisions/0002-integration-tests-against-brokers-in-docker]], [[pages/roadmap/tests-of-everything]]

## [2026-11-12] fix | One exception handler, one 500 body, and the boundary guards seen firing
An exception handler outermost in the pipeline answers `{ "message": "An internal error occurred." }` in every environment. It closed a leak nobody had recorded: in Development the developer exception page echoed the request headers, the API key among them. The queue, topic and session controllers now use the same body as the rest, and the import action no longer returns an exception's message. Two guards are pinned by tests: a foreign `Host` is refused, which also settles that the list in `Program.cs` is the one in effect, and the API process exits with code 1 without a 32-character `API_SECRET`. Api tests 18 to 28. [[pages/services/api]], [[pages/invariants/local-authenticated-api]]

## [2026-11-12] integrate | Code audit, November 2026
Five readers read the Azure provider, the RabbitMQ provider, the API and the two halves of the web app line by line, without running anything, and reported about 118 findings, 17 of them P1 ([[pages/roadmap/code-audit-2026-11]]). The roots that recur: entity names put in URLs unencoded, so a purge or a delete can reach another queue; a selection that survives a connection switch; "all selected" meaning the loaded page; a retry that resends possible duplicates; a RabbitMQ provider whose bulk operations cannot be made safe over the management API. The founding survey's claim that `clear-all-data` has no consumer was wrong and is corrected on the two service pages. Nothing was fixed by the audit.

## [2026-11-12] fix | Clear-all recovers an unreadable workspace and goes through the workspace manager
Making an unreadable `workspace.json` an error had left `clear-all` answering 500, because it read the counts first. The reset is now `ClearAllAsync` on the workspace manager: under its lock, through the atomic save, with counts of zero when the file cannot be read. The controller no longer builds the data path or writes the file. Core tests 65 to 70, Api 17 to 18. [[pages/services/api]], [[pages/services/core]]

## [2026-11-12] fix | The Electron shell waits for the API, shows a failed start, and can kill a stuck child
Four helpers with ten `node:test` tests (`web-app/electron/shell-helpers.js`): external links open only for http and https, the update channel is `latest` or `beta` or refused, the window opens after `/health` answers or an error box names why the API did not start, and the SIGKILL fallback asks whether the child exited instead of whether a signal was sent. Emojis left the log strings. The wiring in `main.js` has no automated test, and whether the kill timer survives a real quit is unverified. [[pages/services/electron-shell]]

## [2026-11-12] fix | Workspace storage: no raw secret in the save response, every field persisted, an unreadable file is an error
`FileWorkspaceManager` gained one merge used by save and import, so an update keeps the RabbitMQ fields and a masked password keeps the stored one; the save returns the masked clone; an import for an unknown id never stores the mask; an unreadable `workspace.json` throws instead of reading as empty; the write goes through a temp file and a move, and reads take the lock. Core tests 54 to 65, Api 14 to 17. One gap added: `clear-all` now fails on an unreadable file. [[pages/services/core]], [[pages/invariants/secrets-masked-at-the-api-boundary]]

## [2026-11-12] fix | CI runs the web tests; the release runs CI and checks the tag
The web job runs `npm test -- --watch=false` and the Electron helper tests before the build. The release workflow needs a `verify` job that calls CI on the tagged commit and a `verify-version` job that fails when the tag is not `v` plus the `package.json` version. Not yet exercised by a real tag. [[pages/conventions/testing]], [[pages/services/electron-shell]]

## [2026-11-12] fix | The web suite was never red; the gate ran the wrong command
The founding recorded 12 failing web tests and ten spec files that never run. Both came from running plain `npx vitest`, which has no Angular compiler. `npm test -- --watch=false` (`ng test`) runs all 21 spec files: 519 pass, 8 are skipped in `metrics.service.spec.ts`. The hooks, the agents, the pipeline skill, root `CLAUDE.md`, the PR template and the pages now name that command; the `vitest.config.ts` the builder never read was removed. [[pages/conventions/testing]], [[pages/services/web-app]]

## [2026-11-12] integrate | Improvement plan
The founding survey, a dependency audit and a read of the release workflow became one ordered plan in seven phases ([[pages/roadmap/improvement-plan]]): land what is open, make the gates tell the truth, stop losing messages and leaking secrets, a release that works on three systems, dependencies, the API boundary, then tests and structure. New findings went to [[pages/roadmap/followups]]: the release runs no test, the packaged API needs the .NET runtime and is shared across architectures (inferred), and `npm audit` reports 20 advisories in what ships, 11 of them high. Nothing was changed in the product.

## [2026-11-12] integrate | The vault and the agent harness are founded
The repo gains `CLAUDE.md` with ten rules, `AGENTS.md`, the `.claude/` harness (four agents, seven hooks with self-tests, the `explorer-pipeline` skill, the `explorer-review` workflow, the wiki skills) and this vault ([[pages/decisions/0001-in-repo-vault-and-agent-harness]]). Four service pages, the project map, five invariants and three conventions were written from the code; 616 citations resolve. The survey recorded its findings without fixing any: RabbitMQ bulk operations consume before they republish, the save-connection response returns raw secrets, an update drops RabbitMQ fields, the web suite fails 12 tests and ten spec files never run ([[pages/roadmap/followups]]). .NET: 54 and 14 tests green, build at 0 warnings.
