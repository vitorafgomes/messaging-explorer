---
title: "Api: Controllers"
version: "1.0"
date: 2026-11-13
updated: 2026-11-24
changes: "v1.0: split out of the Api service page"
page_type: service
status: active
description: "Read when a change touches which controller owns a route, the static active-provider slot and its lock, or how an entity name travels in the path."
source:
  - src/ServiceBusExplorer.Api/Program.cs
  - src/ServiceBusExplorer.Api/Controllers/
  - src/ServiceBusExplorer.Api/Monitoring/
  - src/ServiceBusExplorer.Api/appsettings.json
  - src/ServiceBusExplorer.Api.Tests/
  - src/ServiceBusExplorer.Core/Services/FileWorkspaceManager.cs
  - src/ServiceBusExplorer.Core/Services/UnconfiguredMetricsService.cs
  - web-app/electron/main.js
reliability: high
---

# Api: Controllers

One topic of [[pages/services/api|Api]]; the map lists the others.

## Controllers

All controllers are `[ApiController]`, transient; all but `SessionsController` carry `[Route("api/[controller]")]`.

| Controller | Route groups | Provider source |
|---|---|---|
| `ConnectionsController` (`.../ConnectionsController.cs:11`) | saved-connection CRUD (`GET`, `GET {id}`, `POST`, `DELETE {id}`), `test`, lifecycle (`{id}/connect`, `disconnect`, `status`), `providers`, `providers/{type}/capabilities`, `export`, `import`, `export-full`, `import-full`, `DELETE clear-all` | Owns the slot |
| `ConnectionGroupsController` (`.../ConnectionGroupsController.cs:9`) | group CRUD (client / environment tree) | none (uses `IConnectionGroupManager`) |
| `QueuesController` (`.../QueuesController.cs:9`) | entity CRUD, peek (`messages`, `deadletter`, `transferdeadletter`), search (`messages/search`, `deadletter/search`, `transferdeadletter/search`), send (single and `messages/batch`), receive (`messages/receive`), `messages/cancel-scheduled`, DLQ resubmit (single and `resubmit-batch`, the batch also for `transferdeadletter`), purge (`DELETE messages`, `DELETE deadletter`), `delete-batch` (main, dead-letter and transfer dead-letter), `move-batch` (main and dead-letter) | `ConnectionsController.GetCurrentProvider()` |
| `TopicsController` (`.../TopicsController.cs:9`) | topic CRUD, send to topic, subscription CRUD, then the same peek/search/receive/resubmit/purge/delete-batch/move-batch groups under `{topic}/subscriptions/{sub}/...`, with cancel-scheduled at the topic level, never on a subscription | same |
| `SessionsController` (`.../SessionsController.cs:15`) | under a queue or a subscription: list sessions (passive), one session's detail, its messages, its state write (`PUT`) | same |
| `NamespaceController` (`.../NamespaceController.cs:16`) | `export` and `import` of the entity definitions | `ConnectionsController.GetCurrentProvider()` |
| `MetricsController` (`.../MetricsController.cs:12`) | Azure Monitor series for `queues/{q}`, `topics/{t}`, `topics/{t}/subscriptions/{s}` | none (uses `IMetricsService`) |
| `AzureDirectoryController` (`src/ServiceBusExplorer.Api/Controllers/AzureDirectoryController.cs#AzureDirectoryController`) | `api/azure-directory`: `POST sign-in` (Microsoft or the Azure CLI; answers the account and tenant), `GET subscriptions`, `GET subscriptions/{subscriptionId}/namespaces`, `POST sign-out`; 409 without a sign-in, 400 for another auth type, a failed sign-in or an ID that is not a GUID, 502 when Resource Manager failed, each `{message, code}`; the token stays in [[pages/services/core/azure-directory]] | none (uses `AzureNamespaceDirectory`) |
| `MonitoringController` (`.../MonitoringController.cs:8`) | `snapshot`, `history`, `counts` (one entity now) | `MonitoringStore`, read for the provider of the request; `counts` calls that provider |
| `LocalBrokersController` (`src/ServiceBusExplorer.Api/Controllers/LocalBrokersController.cs#LocalBrokersController`) | `api/local-brokers`: `GET`, and `POST {broker}`, `POST {broker}/start`, `POST {broker}/stop`, `DELETE {broker}` for `servicebus` or `rabbitmq` only; [[pages/services/api/local-brokers]] | none (uses `LocalBrokerService`) |
| `HistoryController` (`src/ServiceBusExplorer.Api/Controllers/HistoryController.cs#HistoryController`) | `api/history`: `GET`, `PUT settings`, `DELETE`; [[pages/services/api/history]] |

Paths in the table abbreviate `src/ServiceBusExplorer.Api/Controllers/`.

### How the active provider is obtained

`QueuesController`, `TopicsController` and `SessionsController` take only a logger. Each declares a private static `GetProvider()` that returns `ConnectionsController.GetCurrentProvider()` (`src/ServiceBusExplorer.Api/Controllers/QueuesController.cs#GetProvider`, `src/ServiceBusExplorer.Api/Controllers/TopicsController.cs#GetProvider`, `src/ServiceBusExplorer.Api/Controllers/SessionsController.cs#GetProvider`). That reads the active provider of the registry of open providers (`src/ServiceBusExplorer.Api/Connections/ProviderRegistry.cs#ProviderRegistry`, `src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#Registry`), one for the process. `MonitoringBackgroundService` polls every open provider of the registry, and the routes of `MonitoringController` act on the provider of the request (`src/ServiceBusExplorer.Api/Monitoring/MonitoringBackgroundService.cs#StartCycle`, `src/ServiceBusExplorer.Api/Controllers/MonitoringController.cs#GetCounts`).

Consequences:

- One active connection per process, shared by every client of the API. Connecting replaces it for everyone ([[pages/invariants/provider-boundaries]]).
- With no connection, every provider-backed action returns 400 `{message:"No messaging provider connected..."}` (`src/ServiceBusExplorer.Api/Controllers/QueuesController.cs#NoProviderConnected`), the same text duplicated in each of the three controllers.
- Since 2026-11-26 a provider that leaves the registry is disconnected and disposed only when no action still uses it: `src/ServiceBusExplorer.Api/Connections/ProviderLeaseFilter.cs#ProviderLeaseFilter` holds the provider of the request while an action of the queues, topics, sessions, namespace and monitoring controllers runs (`src/ServiceBusExplorer.Api.Tests/ProviderRegistryTests.cs#A_call_to_a_broker_that_is_still_running_keeps_its_provider_open_through_a_connect_to_another_and_it_closes_when_the_call_ends`). The MCP tools and the Monitoring poll take no lease. The registry can hold several providers ([[pages/decisions/0010-several-connections-open-at-the-same-time]]): `connect?keepOthers=true` keeps the others, `POST {id}/disconnect` closes one, and stopping the API closes all; a route acts on the connection its request names in `X-Connection-Id`, on the active one when it names none, and answers 409 "That connection is not open." when it names one that is not open, reaching no broker (`src/ServiceBusExplorer.Api.Tests/NamedConnectionTests.cs#Every_route_reaches_the_connection_the_request_names_and_never_the_other`). The web app sends no such header yet. `GET {id}/capabilities` answers what one open connection can do, and `GET open` lists the open ones with their broker and which is active (`src/ServiceBusExplorer.Api.Tests/OpenConnectionsRouteTests.cs#Two_open_connections_of_one_kind_of_broker_each_answer_their_own_capabilities`).
- `Connect` creates and connects the new provider before the swap (`.../ConnectionsController.cs:240-243`); if creation throws, the previous provider stays active and the caller gets 500.
- `GetStatus` answers the target, the provider and, since 2026-11-19, `connectionId`: the id of the stored connection that is active, kept beside the provider slot and cleared by a disconnect, by clearing the data and by the deletion of that connection (`src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#GetStatus`, `src/ServiceBusExplorer.Api.Tests/ConnectionLastUsedTests.cs#The_status_names_the_stored_connection_that_is_active_and_names_none_after_a_disconnect`). With no provider set it falls back to the legacy `IServiceBusService` and names none.

### Entity names in the path

An entity, topic, subscription or session name is one path segment, sent percent-encoded by the web app ([[pages/services/web-app]]). Kestrel decodes every escape in the path except `%2F`, so by default the route value of `/api/queues/a%2Fmessages` is the literal `a%2Fmessages`, while `%25`, `%23`, `%3F` and `%20` are decoded: a raw `a%252Fb` and a raw `a%2Fb` both reach the action as `a%2Fb`. Decoding the route value again would turn the first into `a/b`, so the route value alone cannot be fixed.

`RawTargetRouteValuesAttribute` (`src/ServiceBusExplorer.Api/Controllers/RawTargetRouteValuesAttribute.cs#RawTargetRouteValuesAttribute`), a resource filter on `QueuesController`, `TopicsController`, `SessionsController` and `MetricsController` (`src/ServiceBusExplorer.Api/Controllers/QueuesController.cs#[ApiController, RawTargetRouteValues]`), runs before model binding and replaces each whole-segment route value with the matching segment of the raw request target, decoded once (`src/ServiceBusExplorer.Api/Controllers/RawTargetRouteValuesAttribute.cs#Apply`): `a%2Fmessages` reaches the provider as `a/messages`, `a%252Fb` as `a%2Fb`, `50%25off` as `50%off`. It replaces a value only when the raw target is an origin-form path with as many segments as the route pattern (`:47`) and the raw segment decodes, `%2F` kept, to the value routing produced (`:57`); otherwise, for example a raw target with dot segments that Kestrel normalised, the routed value is left as it was. Routes are unchanged. `ConnectionsController` and `ConnectionGroupsController` carry ids, not names, and do not use it.

Pinned through Kestrel (`WebApplicationFactory.UseKestrel`) by `src/ServiceBusExplorer.Api.Tests/EntityNameRoutingTests.cs`: deleting the queue `a/messages` calls `DeleteQueueAsync("a/messages")` and nothing else (`:98`); purging `orders#1` calls `PurgeMessagesAsync("orders#1")` and nothing else (`:106`); eight queue names on six queue operations (`:122`), a topic and subscription with `/` (`:144`), a session id with `/` and a space on the six session-id routes and the two lists (`:248`) and the three metrics routes (`:176`) reach the provider or the metrics service unchanged; the fallback branches are driven directly (`:197`, `:210`).

**Capabilities are those of the connection (2026-11-16).** `GET connections/providers/{type}/capabilities` answers the connected provider's capabilities when its type is the one asked, and the factory's otherwise, and carries `supportsMessageCounts` (`src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#GetProviderCapabilities`). On the emulator the transfer dead-letter routes answer 400 before the broker is called. Pinned by `src/ServiceBusExplorer.Api.Tests/MessageRouteTests.cs#The_capabilities_of_the_connected_provider_are_those_of_its_connection_so_the_emulator_says_it_reports_no_counts_and_has_no_transfer_dead_letter_queue` and `src/ServiceBusExplorer.Api.Tests/MessageRouteTests.cs#On_the_emulator_the_transfer_dead_letter_queue_is_refused_with_400_and_the_broker_is_not_called`.

**Logs (2026-11-19).** `GET api/logs?after={id}` answers the lines the backend logged since it started and `DELETE api/logs` forgets them (`src/ServiceBusExplorer.Api/Controllers/LogsController.cs#Get`). They are kept in memory only, the last 2000, by a logger provider (`src/ServiceBusExplorer.Api/Logs/RecentLogStore.cs#After`): Information and above for this application's categories, Warning and above for every other. Of an exception a line keeps the names of its types and the method of this application that threw it, never its message or its stack, which can hold a secret (`src/ServiceBusExplorer.Api.Tests/RecentLogTests.cs#A_logged_line_keeps_its_time_level_source_and_words_and_of_an_exception_only_its_type_and_where_it_was_thrown`). Each request that answers 400 or above is a line with its method, its path without the query, its status and how long it took.
