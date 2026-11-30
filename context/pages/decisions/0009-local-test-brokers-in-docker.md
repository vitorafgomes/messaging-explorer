---
title: "ADR 0009 - Local test brokers in Docker, started from Settings"
version: "1.0"
date: 2026-11-23
changes: "2026-11-23: built (the backend): two compose projects, one per broker, and the tests named under Enforcement. 2026-11-23: accepted by the owner with the screen as drawn. 2026-11-23: Add, Start, Stop and Remove per broker, ports of its own, stop inside the API, the order of the pull requests. Initial ADR draft, proposed"
page_type: adr
status: accepted
description: "The local API starts an Azure Service Bus emulator and a RabbitMQ in Docker, each added, started and stopped from Settings, none by default, through a fixed docker compose command, and adds a connection for each."
supersedes: ""
superseded_by: ""
source:
  - chat
  - dev/brokers/docker-compose.yml
  - context/prototypes/web-app/Settings.dc.html
reliability: medium
---

# ADR 0009 - Local test brokers in Docker, started from Settings

> The local API starts an Azure Service Bus emulator and a RabbitMQ in Docker when the user adds and starts each one in Settings. Nothing starts with the app, nothing is installed on the computer, and the emulator's license is accepted by the user, never by the app.

## Status

- [ ] Proposed
- [x] Accepted
- [ ] Deprecated / superseded

## Context

The owner asked on 2026-11-20 for a broker to try the app with, as an option in Settings, and set the conditions that day: "tem que ser opcoes de executar em docker e nao instalar nada em maqiuna"; "nao tem que ter os dois servicos startados sempre so se o usuario quiser"; and, without Docker, neither can be turned on. The screen is drawn on the Settings artboard as the group "Local test brokers" (`context/prototypes/web-app/Settings.dc.html`), with its states: off, no Docker, starting, running, failed. On 2026-11-23 the owner asked to build it.

The repository already runs both brokers in Docker for a contributor (`dev/brokers/docker-compose.yml`, [[pages/decisions/0002-integration-tests-against-brokers-in-docker]]): RabbitMQ with its management plugin; the emulator Microsoft publishes, the SQL Server it needs, and a proxy that puts its AMQP port and its management port behind one, as a real namespace has. An installed app has none of those files.

Rules this request meets:

- The API has never started a process. Only the shell starts one, the API itself (`web-app/electron/main.js#spawn(executable`). A subprocess is an external call: it ships a test in which it fails ([[pages/conventions/testing]]).
- New routes sit behind the per-launch key like every other ([[pages/invariants/local-authenticated-api]]).
- The RabbitMQ gets a password, which is a secret ([[pages/invariants/secrets-masked-at-the-api-boundary]]).
- No text of a failure of an external system is shown or answered; a failure is a fixed sentence.

Not read, not run: Docker Desktop on Windows and macOS; the SQL Server image on Apple silicon, where it has no native build; how long the first download takes.

## Decision

**Who starts Docker.** The API, not the shell: the web app reaches it through `ApiService` in the desktop app and in a browser alike, and the code is tested in the unit projects. A service in the API owns it; the controllers only call it.

**How.** The `docker` command with its compose plugin, as a subprocess: `docker compose -p <project> -f <file> up --no-start` to add, and `start`, `stop`, `ps` and `down -v` the same way, with two projects, one per broker: `messaging-explorer-local-rabbitmq` and `messaging-explorer-local-servicebus`. One project for both would make a remove's `down -v` take both brokers (corrected on 2026-11-23). Every argument is fixed by the code or is a path the app wrote; nothing the user or a request typed reaches the command line, and no shell is used. The compose file and the configuration files are embedded in the API and written to `local-brokers/` in the data folder at each start, so an edited copy does not survive.

**What runs.** The services of `dev/brokers`, with their images pinned by tag and digest. RabbitMQ is one service. The Service Bus is three: the emulator, its database and the proxy. Each broker starts and stops without the other. Both publish on `127.0.0.1` only, on ports of their own: 5682 and 15682 for RabbitMQ, 5683 for the Service Bus. The artboard drew 5672, 15672 and 5673, which `dev/brokers` and the end-to-end suite use; the artboard changes with the build. The project names differ from the one `dev/brokers` uses, `messaging-explorer-brokers`, so a contributor's containers are never touched.

**Add, then Start and Stop, per broker.** Settled with the owner on 2026-11-23, who asked for "Add" in place of a switch, for the containers to be created at once, and chose one Add per broker. Each broker is in one of these states: not added; adding; added and stopped; starting; running; failed. Add downloads the images, creates the containers, stopped, and adds the connection. Start and Stop act on containers that exist. Remove deletes the containers and the data of that broker after a confirmation. The app does not ask about Docker until the user presses Add.

**Nothing is added by default, and nothing starts with the app.** Whether a broker runs is read from Docker (`ps`), not from a stored flag, so the screen says what is true after a crash or a restart.

**Without Docker.** When the command is absent, the compose plugin is absent or the daemon does not answer, the group says so in one sentence each when the user presses Add, and adds nothing. Asked by the owner on 2026-11-23: when Docker is not installed the group shows how to install it, a button that opens Docker's own install page for the system. The app downloads and installs nothing itself, which is the owner's condition of 2026-11-20.

**The license.** The emulator and its database set `ACCEPT_EULA` only after the user ticked the box in Settings. The acceptance is stored with its date in the settings of the app; the API refuses to add or start the emulator without it, whatever the request says. The RabbitMQ needs none.

**The password.** The app generates a random password for the RabbitMQ when it is added, writes it to an environment file in `local-brokers/` and to the stored connection, and never uses `guest`. It is masked like any password, never logged, and never part of a command line. The emulator uses the development key Microsoft publishes for it, which is not a secret.

**The connections.** When a broker is added, the API adds "Local Service Bus" or "Local RabbitMQ" under a client "Local brokers", environment "Development", which is not production. A connection already there is left as it is. Stopping or removing a broker leaves its connection.

**Adding takes minutes.** An add answers at once that it began; the screen reads the state until the containers exist, with a limit of ten minutes for the download. A start waits for the broker to answer, with a limit of two minutes.

**Failures.** One fixed sentence each: Docker not found; the daemon not running; no compose plugin; a port in use, naming the port; the download failed; the broker did not answer in time; anything else. The output of the command reaches the log only as a line count, never as text, since it can carry paths and the environment.

**Stopping.** Stop stops that broker. Quitting the app stops both, as drawn: the API stops them when it shuts down, within ten seconds, and only when one runs. The shell's quit path is not changed. An API killed without a shutdown leaves them running; the next launch shows them as running. How the shell ends the API, read on 2026-11-23: SIGTERM, then SIGKILL five seconds later on a timer it unrefs (`web-app/electron/shell-helpers.js#stopProcess`); on Linux the stop ran within it (4.9 s, emulator running); on Windows Node ends the process with no signal and the brokers keep running ([[pages/services/api/local-brokers]]).

**Remove.** `down -v` for that broker's services, after a confirmation in the app. It removes the containers and their volumes, never the stored connection and never an image.

**The routes.** `GET /api/local-brokers` (Docker's state and each broker's), `POST /api/local-brokers/{broker}` (add), `POST /api/local-brokers/{broker}/start`, `POST /api/local-brokers/{broker}/stop`, `DELETE /api/local-brokers/{broker}` (remove); `{broker}` is `servicebus` or `rabbitmq`, anything else is refused. All behind the key.

**Not for an assistant.** No MCP tool starts, stops or deletes a local broker.

**Nothing that exists changes.** Asked by the owner on 2026-11-23. The code lives in a folder of its own in the API and a component of its own in Settings; Core, the providers and the existing routes are not touched. The connections are added through the connection manager and known by a fixed id, so the stored file, the mask and the export keep their shape. Existing files change in three places: the registration and the shutdown hook in `Program.cs`, one tag in the Settings template, the embedded files in the project file.

**Order of building,** each a pull request that changes nothing by itself. First the defect found on 2026-11-23: on a broker that reports no counts the automatic resubmit ends at once with zero, and this feature gives every user such a broker. Then the service with its command runner, its failures and the routes, which nothing calls yet. Then the Settings group, which makes it visible.

## Consequences

- **Better:** a user with Docker tries every screen in minutes, with no broker of their own and no account.
- **Worse:** the API gains the power to start a process. It is limited to one command with fixed arguments, and it is the first place a defect would let something else run.
- **Worse:** three images, about 2 GB, and a database for the emulator; a first start that takes minutes and can fail for reasons outside the app.
- **Worse:** the emulator is not the service: it reports no counts and fails differently. The screen says so.
- **Neutral but noteworthy:** the ports are fixed, so a RabbitMQ already on 5672 makes the start fail with a sentence that names the port.

## Alternatives considered

- **The Docker Engine API over its socket, no command.** No dependency on the command being on the path of a desktop app, and no subprocess. Rejected for now: pulls, networks, mounts and health checks written by hand against three operating systems, where compose already does them and `dev/brokers` already proves the file.
- **The shell starts Docker.** Rejected: the browser build would lack it, and the shell's code is tested less than the API's.
- **Start with the app, or keep running after quit.** Rejected by the owner's condition.
- **An installer for RabbitMQ or the emulator.** Rejected by the owner's condition: Docker only.

## What the owner settled

On 2026-11-23, after the screen was drawn on the Settings artboard, the owner said "ok, pode inicar com a implementacao". The four choices this record proposed were put to him and he changed none: the command with its compose plugin; images pinned by tag and digest; the sample entities of `dev/brokers`; a button that only opens Docker's install page.

## Enforcement

Built on 2026-11-23; every test is listed on [[pages/services/api/local-brokers]]. The ones owed here: the command absent, failing and never ending, `src/ServiceBusExplorer.Api.Tests/LocalBrokerServiceTests.cs#Without_Docker` and `src/ServiceBusExplorer.Api.Tests/LocalBrokerCommandTests.cs#A_command_that_never_ends_is_killed_at_its_limit`; the emulator without the acceptance, `src/ServiceBusExplorer.Api.Tests/LocalBrokerServiceTests.cs#The_emulator_is_refused_without_the_acceptance`; no request text in the arguments, `src/ServiceBusExplorer.Api.Tests/LocalBrokerCommandTests.cs#The_command_is_docker_compose_with_fixed_arguments_and_no_text_of_a_request`; the password, `src/ServiceBusExplorer.Api.Tests/LocalBrokerMaskingTests.cs#The_generated_password_is_never_answered_never_logged_and_never_on_a_command_line`.
