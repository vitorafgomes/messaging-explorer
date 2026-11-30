---
title: "Api: Hot spots and known gaps"
version: "1.0"
date: 2026-11-13
updated: 2026-11-23
changes: "2026-11-23: what the local test brokers did not run. v1.0: split out of the Api service page"
page_type: service
status: active
description: "Read when a change touches a hot spot of the Api project or a gap recorded as it was found."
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

# Api: Hot spots and known gaps

One topic of [[pages/services/api|Api]]; the map lists the others.

## Hot spots

- `src/ServiceBusExplorer.Api/Program.cs#FileWorkspaceManager` - the auth middleware; hand-rolled, ordering relative to `MapGet("/health")` and CORS matters.
- `src/ServiceBusExplorer.Api/Connections/ProviderRegistry.cs#ProviderRegistry` - the registry of open providers, one for the process, and which is active.
- `src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#SaveConnection` - `SaveConnection` merge logic and the metadata-only shortcut.
- `src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#ImportFullConfiguration` - `clear-all`.
- `src/ServiceBusExplorer.Api/Controllers/QueuesController.cs#ResubmitDeadLetterMessage` and `src/ServiceBusExplorer.Api/Controllers/TopicsController.cs#ResubmitDeadLetterMessage` - batch DLQ resubmit entry points; queue and topic copies are hand-duplicated, so a change must be made twice.

## Known gaps

- The MCP tools and the Monitoring poll use the active provider with no lease, so a connect or a disconnect can dispose it under them; the controller actions hold one since 2026-11-26 (`src/ServiceBusExplorer.Api/Connections/ProviderRegistry.cs#ProviderRegistry`).
- 503 detection by substring of an exception message: `src/ServiceBusExplorer.Api/Controllers/MetricsController.cs#GetQueueMetrics`, `src/ServiceBusExplorer.Core/Services/UnconfiguredMetricsService.cs#UnconfiguredMetricsService`.
- CORS allows origin `null`, which any `file://` or sandboxed page also sends; the API key is the real control: `src/ServiceBusExplorer.Api/Program.cs#"null")`.
- Metadata-only detection ignores `AuthType`, tenant, namespace and client secret, so changing only those skips the connection test: `src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#SaveConnection`.
- `import-full` is not atomic (groups then connections): `src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#ImportFullConfiguration`.
- Receive (destructive) and single resubmit ignore the request token: `src/ServiceBusExplorer.Api/Controllers/QueuesController.cs#ReceiveMessages`, `src/ServiceBusExplorer.Api/Controllers/QueuesController.cs#ResubmitDeadLetterMessage`.
- Monitoring polls whether or not anyone is looking; the queue and topic lists take no token, so the stopping token stops only the subscription reads between topics; the poll keeps a reference to the last (possibly disposed) provider; a failed poll is shown to the app only by its time, never by its cause: `src/ServiceBusExplorer.Api/Monitoring/MonitoringBackgroundService.cs#_timeProvider`, `src/ServiceBusExplorer.Api/Monitoring/MonitoringBackgroundService.cs#CollectAsync`.
- Legacy `IServiceBusService` is still registered and consulted by `status`, `disconnect` and `clear-all`: `src/ServiceBusExplorer.Api/Program.cs#FileWorkspaceManager`, `src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#Disconnect`, `:326`.
- Untested controllers listed under Testing footprint ([[pages/services/api/tests]]); the largest surface (queues, topics) has its 500 body, the name each route hands the provider, the entity administration routes and, since 2026-11-12, the message routes pinned; the topic read is pinned since 2026-11-14 (`src/ServiceBusExplorer.Api.Tests/EntityAdministrationTests.cs#A_topic_read_answers_each_subscriptions_status_and_rule_count_and_passes_the_request_token`); the other entity reads and the deletes are not.
- The local test brokers ([[pages/services/api/local-brokers]]) were run against real Docker only on Linux, by hand on 2026-11-23. Not run: Docker Desktop on Windows and macOS, the SQL Server image on Apple silicon, the `docker` folders of macOS (`src/ServiceBusExplorer.Api/LocalBrokers/DockerComposeRunner.cs#MacFolders`), and how long a first download takes. On Windows the shell ends the API with no signal (`web-app/electron/shell-helpers.js#stopProcess`), so the stop at quit does not run there and the brokers keep running until the next launch shows them; whether `dotnet run` in development passes SIGTERM on was not checked. A data folder Docker Desktop does not share makes a start fail as `other`.
- The docker process inherits `DOCKER_HOST` and `DOCKER_CONTEXT` from the environment of the app, so a user who set them points the local brokers at that daemon. The RabbitMQ definitions file, which holds the generated password in plain text beside the stored connection, stays in the data folder after Remove (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerFiles.cs#Write`). A broker left running by an API that was killed is stopped at the next quit only if its state was read in that launch. Found by the review of 2026-11-24, not changed.
