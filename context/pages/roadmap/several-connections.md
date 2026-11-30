---
title: "Several connections open at the same time: what has to change"
version: "1.1"
date: 2026-11-26
changes: "v1.1: step 0, the tests that hold today's behaviour. Initial plan page, from two readings of the code on 2026-11-25 and 2026-11-26"
page_type: roadmap
status: active
description: "Read before building ADR 0010: everything in the API and in the web app that assumes one connected broker, the order to change it in, the tests each step starts with, and what the owner still has to settle."
updated: 2026-11-26
source:
  - chat
  - src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs
  - src/ServiceBusExplorer.Api/Mcp/McpToolCalls.cs
  - web-app/src/app/core/services/connection.service.ts
  - web-app/src/app/core/services/provider.service.ts
  - web-app/src/app/features/entities/connection-context.ts
reliability: medium
---

# Several connections open at the same time: what has to change

> Steps 1 to 4 are built, since 2026-11-26, all in the API, step 5 in part, step 6 and step 7: several connections can be open at once, Entities shows the entities of each, and the panel and the dialogs work on one of them at a time. The decision is [[pages/decisions/0010-several-connections-open-at-the-same-time]], accepted by the owner on 2026-11-26. This page is the inventory behind it and the order of work.

The owner asked on 2026-11-25 to be connected to several brokers at once, in any mix: his example is four connections to one kind of broker and two to the other, each in its own block of Entities. The inventory below was read from the code by two independent readings, one of the API and one of the web app; it was not run.

## What assumes one connection today

### The API

- **One static slot.** `src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#GetCurrent` and `#GetCurrentProvider` answer the one provider. Queues, Topics, Sessions, Namespace, Monitoring and History controllers read it through their own `GetProvider`, and so do the MCP tools, the Monitoring poll and the history filter. Every route that sends, receives, resubmits, moves, deletes or purges is on that path.
- **Two helpers read the slot themselves** instead of taking the provider: the batch send and the deferred batch of the queues controller, which the topics controller also calls.
- **Connecting replaced and disposed the old provider with no lease,** and nothing disposed it at shutdown. Both were closed by step 1 ([[pages/services/api/controllers]]).
- **Capabilities are answered by broker type,** not by connection (`src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#GetProviderCapabilities`). An emulator and a namespace are both Azure Service Bus and differ in what they report.
- **Monitoring is one.** One store of snapshots with no connection in them, one poll, one set of per-queue counts for the processed numbers.
- **The history** keys readings by connection id and operations by connection name; the hour totals of the app have no connection at all, by design.
- **The status route** answers one target, one type, one connection id.
- **Azure sign-in in the browser is shared per tenant** for the whole process (`src/ServiceBusExplorer.Core/Providers/Azure/AzureCredentialFactory.cs#ForDirectory`), on one fixed loopback port. Two connections of one tenant share a sign-in, which is what is wanted. Two tenants signing in at the same moment was not tested.
- **The providers themselves hold no shared state:** each Azure and each RabbitMQ provider owns its clients, its channel and its HTTP client. Two of one kind, or one of each, can live side by side as they are. Core needs no change for this.
- **The unit tests of the API share the slot** across every host they start, which is one reason they do not run in parallel.

### The web app

- **One connection state.** `web-app/src/app/core/services/connection.service.ts#ConnectionService` holds one status, one id, one target; the route guard, the toolbar and eleven screens and services follow it.
- **One set of capabilities for the whole app,** cached by broker type (`web-app/src/app/core/services/provider.service.ts#ProviderService`), read in about thirty places: the tree, the entity panel, the messages dialog (about fifteen reads), send, the automatic resubmit, Monitoring, the rules, the sessions. With a Service Bus and a RabbitMQ open together these would read the wrong broker's abilities and the wrong words ("queue" and "binding").
- **No dialog knows its connection.** Every dialog receives names only and reads the connection, the environment and the capabilities from global state when it opens (`web-app/src/app/features/entities/connection-context.ts#readConnectionContext`). No open dialog reacts when the connection changes.
- **No service call names a connection.** Queue, topic, session, definitions, monitoring and history services send nothing that says which broker is meant.
- **State keyed by entity name only:** the counts shown in the tree, the dead-letter alerts of the bell, the saved message filters, the selection of messages, and the runs of the automatic resubmit. Two connections with a queue of the same name collide in every one of them.
- **One tree, one selection, one Monitoring screen,** and one environment chip in the toolbar.
- **A change of connection stops every automatic resubmit,** twice, on purpose. With several open, a run belongs to one connection and the others must not stop it.
- **The tray of the desktop app** marks one connection with a radio item. The mark changes only on a click in the tray, not when a connection is made inside the app; that is a defect of today.

## The tests that hold today's behaviour (step 0)

Measured on 2026-11-26, before any change. The API tests run with coverage: the controllers, the MCP tools, Monitoring and the history that this plan touches have between 80 and 100 percent of their lines run by a test. Every file of the web app this plan touches has a spec; the coverage of the web app was not measured, since the package that measures it is not installed.

Closed that day: no route of the queues or topics controllers had a test for "no broker connected", the branch step 2 rewrites. `src/ServiceBusExplorer.Api.Tests/NothingConnectedTests.cs#Every_route_that_needs_a_broker_refuses_with_one_sentence_when_none_is_connected` reads the 77 routes of the queues, topics and sessions controllers from the running app and asserts each refuses with the same sentence.

Still open, to close before the step that touches each:

- **Before step 1:** a disconnect when nothing is connected and its failure; an old provider that fails to disconnect when another connects; a provider disposed while a call uses it; the branches of clear all data and of the full export and import that no test runs.
- **Before step 2,** closed with it: the three topic routes no test ran are run by the tests of the named connection. Still open: the failure of the list of subscriptions.
- **Before step 5:** the service methods their own spec never calls: the lists of queues and topics, the two settle calls of each, the namespace properties, the Monitoring snapshot and history, and most of the connection service (test, delete, status, export, import, clear all). The end-to-end suite connects to one broker at a time.

## Order of building

Each step is its own pull request, starts with its failing tests, and leaves the app working as it does today until the next one. A step that touches a route that moves or removes messages is a sensitive change, with a mutation proof per guard and a review.

| # | Step | First tests |
|---|---|---|
| 1 | Built 2026-11-26, a connect still closing the others unless it says `keepOthers=true`. **API: a registry of open providers,** as a registered service in place of the static slot, with the active one kept. Connect adds, disconnect closes one by id, the old disconnect closes the active one. A provider in use is not disposed under a running request. The registry is disposed at shutdown. | Two providers open, each answered by its id; a disconnect while a call runs lets the call finish; shutdown disposes both. |
| 2 | Built 2026-11-26, with the history filter and the hours route of step 3. **API: every route resolves its provider from the request.** A header names the connection; none means the active one; one that is not open is refused with 409 and a fixed sentence, and no provider is called. The two helpers that read the slot take the provider. | Per controller: two providers open, the request names one, the other was never called. The named connection not open: 409, nothing called. |
| 3 | Built 2026-11-26: `GET api/connections/{id}/capabilities` and `GET api/connections/open`; the status route still answers the active one. **API: capabilities, status and history per connection.** Capabilities by connection id; a status that lists every open connection; the history filter records the connection of the request. | An emulator and a namespace open together answer different capabilities; an operation on the second connection is recorded under its name. |
| 4 | Built 2026-11-26. **API: Monitoring per connection.** One poll, one store and one set of processed counts per open connection; routes take the connection. A slow broker never delays another's poll. | Two brokers polled; one fails, the other's snapshot is fresh; closing one stops its poll and forgets its snapshots. |
| 5 | In part, 2026-11-26: a call can name its connection, and every dialog and every run of the automatic resubmit is bound to the one it was opened or started on, and a selection carries its connection, which the entity panel and the components inside it act on. The line that says where a dialog acts names the dialog's own connection, its broker read from the open connections. The host the messages dialog prints while it loads and the label and the environment of a run are those of their own connection. Owed: the tree and its builder, the Queues, Topics and Monitoring screens; capabilities and words per connection; the counts, alerts, filters and selections keyed by name. **Web: the connection travels with the entity.** The API service takes the connection of each call; every service method takes it; a tree node and every dialog's data carry it; capabilities, words and environment are read for that connection. State keyed by name gains the connection. | A dialog opened on a queue of one connection still calls that connection after another is selected; two queues of one name keep separate counts, alerts, filters and runs. |
| 6 | Built 2026-11-26: a connect keeps the others, each open connection is marked Connected with its own Disconnect, and Open entities on another open connection makes it the active one through `POST api/connections/{id}/activate`, closing none; Entities and Monitoring still show the active connection only. A run of the automatic resubmit stops only when its own connection closes. **Web: Connections.** Connect adds, Disconnect closes one, several marked Connected, as `context/prototypes/web-app/Connections.dc.html` draws in its state `severalConnected`. | The specs of the screen; an end-to-end test with the two brokers of `dev/brokers` open at once. |
| 7 | Built 2026-11-26, but for what is named owed: with several connections open Entities draws one block for each, named by its environment, its name and its broker, and under each the tree of its own connection, all at the same time (`web-app/src/app/features/entities/connection-blocks.component.ts#ConnectionBlocksComponent`). Each tree reads its own connection, its words and what its broker can do (`web-app/src/app/features/entities/entities-tree.component.ts#connectionId`, `web-app/src/app/core/services/tree-data-builder.service.ts#buildTree`), so the same name on two brokers stays under its own. The head of a block hides or shows its entities without disconnecting, remembered on this computer (`web-app/src/app/core/services/hidden-connections.service.ts#HiddenConnectionsService`), and the toolbar says how many are connected and how many are shown. The panel, the dialogs and the words of the rest of the app still follow one connection, so picking an entity, Create or the definitions on a block of another connection first makes that connection the active one. As the owner asked on 2026-11-26, with several open the toolbar names no single environment or broker, and a hidden block has no sentence under it; the artboard draws the toolbar the same way. Since 2026-11-27, as the owner chose, the toolbar count opens a list to connect or disconnect in place (`web-app/src/app/features/connections/open-connections-menu.component.ts#OpenConnectionsMenuComponent`) and one filter and one Refresh above the blocks serve every tree, as the artboard draws; Export and Import of definitions stay on each block. Owed: the counts a tree shows for a connection that is not the active one are those of its last read. **Web: Entities.** One block per open connection with its environment and broker, the eye that hides and shows, the toolbar count, as `context/prototypes/web-app/Main.dc.html` draws in its state `severalConnections`. | The specs of the tree; end to end: a purge on one block leaves the same-named queue of the other untouched. |
| 8 | In part, 2026-11-26, as the owner asked that day ("o monitoring tem que ver os dois", "se tiver deadletter de qualquer um tem que mostrar no sino"): the bell lists the subscriptions with dead-letter messages of every open connection, each named by its connection (`web-app/src/app/core/services/other-connections-alerts.service.ts#OtherConnectionsAlertsService`), and Monitoring has a section Connected brokers with the totals of each open connection (`web-app/src/app/features/monitoring/monitoring-connections.component.ts#MonitoringConnectionsComponent`); both read the last poll the API made of each connection. A click on the open block of Entities hides it. The end-to-end suite reads Connected brokers with the two brokers of `dev/brokers` open. The tray marks every open connection, read from the API when the page says the open connections changed. Owed: an end-to-end test of the bell, whose seed has no subscription with dead-letter messages and whose emulator did not dead-letter an expired message of a subscription when a test tried on 2026-11-26; the tables and charts of Monitoring for more than one connection at once, drawn as design in the state `severalConnections` of `context/prototypes/web-app/Monitoring.dc.html` and waiting for the owner's word. Queues with dead-letter messages are in the bell since 2026-11-27, as the owner chose that day. **Web: Monitoring, the bell, the automatic resubmit, the tray.** One connection chosen on Monitoring; alerts and runs name their connection; a disconnect stops only that connection's runs; the tray marks every open one. | A run on one connection keeps going when another connects or disconnects. |

Steps 1 to 4 change nothing a user sees: the web app keeps sending no header and acts on the active connection.

## Runs and several connections

Since 2026-11-26 several connections can be open, a run is bound to the connection it started on, and a connect or an activate closes none, so neither stops a run of a named connection. Before the web app posts the disconnect of one connection while another stays open, the active one included, it stops the runs of that connection only and waits until each has ended (`web-app/src/app/core/services/connection.service.ts#onBeforeClose`, `web-app/src/app/core/services/resubmit-run.service.ts#stopConnection`). A run started while the active connection has no stored id follows the active broker, so it is stopped the same way before a connect or an activate changes that broker (`web-app/src/app/core/services/connection.service.ts#afterUnnamedEnds`). Before a disconnect that leaves nothing open or a clear of all data, it stops every active run and waits until each has ended (`web-app/src/app/core/services/connection.service.ts#afterSwitchHook`, `web-app/src/app/core/services/resubmit-run.service.ts#stopAll`)

The rule these sentences serve is on [[pages/invariants/bulk-operations-are-at-least-once]]: Stop cancels, and a run is never resumed.

## Risks

- **An operation on the wrong broker.** The reason for the explicit connection on every call and for the 409. The defect to fear is a call that forgets the connection and silently acts on the active one: once step 5 is done, a request with no header from the web app should be refused too, and a test should say so.
- **Same names on two brokers.** Every cache and every key by name; step 5 lists them.
- **Production beside production.** Two blocks marked production side by side; every confirmation must name the connection and the environment, which [[pages/conventions/ui]] already requires.
- **The size of step 5.** About thirty reads of capabilities and every dialog. It is one change in kind, but it touches most of the app; it can be cut by screen, each screen switched whole.
- **Cost.** One poll per open connection, and one set of sockets each.

## What stays as it is

The providers in Core; the MCP server, which keeps acting on the active connection; a move, which stays inside one connection; the stored connections, their masks and their export.

## What the owner settled

On 2026-11-26, as the decision records: at most ten open at once, of any mix; Monitoring one connection at a time; the MCP server on the active connection; no move between two connections. Still open: two Azure sign-ins of different tenants at the same moment, which only the owner can test against real tenants.

## Not verified

- Nothing was run: this is a reading of the code.
- The entity panel and the messages dialog were searched, not read whole; a read of capabilities or of the current connection may be missing from the count.
- What an open provider of each kind costs in memory and sockets.
