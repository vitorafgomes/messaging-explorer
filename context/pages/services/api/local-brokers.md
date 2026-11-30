---
title: "Api: Local test brokers"
version: "1.0"
date: 2026-11-23
changes: "v1.0: first version, the service and the routes of ADR 0009; a screen calls them since 2026-11-24"
page_type: service
status: active
description: "Read when a change touches src/ServiceBusExplorer.Api/LocalBrokers/, LocalBrokersController, the api/local-brokers routes, the docker compose command, local-brokers.json or the shutdown hook in Program.cs."
source:
  - src/ServiceBusExplorer.Api/LocalBrokers/
  - src/ServiceBusExplorer.Api/Controllers/LocalBrokersController.cs
  - src/ServiceBusExplorer.Api/Program.cs
  - src/ServiceBusExplorer.Api/ServiceBusExplorer.Api.csproj
  - src/ServiceBusExplorer.Api.Tests/
  - web-app/electron/shell-helpers.js
  - context/pages/decisions/0009-local-test-brokers-in-docker.md
  - chat
reliability: high
---

# Api: Local test brokers

One topic of [[pages/services/api|Api]]; the map lists the others. The API adds, starts, stops and removes a RabbitMQ and an Azure Service Bus emulator in Docker, as [[pages/decisions/0009-local-test-brokers-in-docker]] decides. [[pages/services/web-app/features-settings-local-brokers]] calls them.

## Contract

Five routes, behind the key middleware like every other ([[pages/invariants/local-authenticated-api]]); `{broker}` is exactly `servicebus` or `rabbitmq`, compared ordinally (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerDefinition.cs#Find`), and anything else answers 404 `{ "message": "There is no local broker of that name." }` before any command (`src/ServiceBusExplorer.Api/Controllers/LocalBrokersController.cs#UnknownBroker`).

| Route | Answers |
|---|---|
| `GET /api/local-brokers` | 200, the state below |
| `POST /api/local-brokers/{broker}` | 202 and the add runs in the background; the body is optional, `{ "licenseAccepted": true }` accepts the emulator's license once |
| `POST /api/local-brokers/{broker}/start` | 202 and the start runs in the background |
| `POST /api/local-brokers/{broker}/stop` | 204; 502 with the failure's sentence |
| `DELETE /api/local-brokers/{broker}` | 204; 502 with the failure's sentence |

409 with a fixed sentence (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerService.cs#Busy`, `#NotAdded`, `#LicenseNotAccepted`): any operation while another one holds that broker; a start or a stop of a broker not added; a start of the emulator without the stored acceptance, whatever the request says; an add of it whose body does not carry `licenseAccepted: true` while none is stored. An acceptance or a removal that cannot be written is not kept in memory either (`src/ServiceBusExplorer.Api.Tests/LocalBrokerServiceTests.cs#A_license_whose_acceptance_cannot_be_stored_is_not_taken_as_accepted`). The docker process does not receive `API_SECRET` (`src/ServiceBusExplorer.Api/LocalBrokers/DockerComposeRunner.cs#StartInfo`). A remove of a broker not added runs `down -v`, which removes nothing that is not there.

The state, camelCase (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerState.cs#LocalBrokersView`): `docker` is `notAsked`, `available`, `notFound`, `notRunning` or `composeMissing`, from the last command this process ran; `brokers` lists `servicebus`, then `rabbitmq`, each with `id`, `name`, `state` (`notAdded`, `adding`, `stopped`, `starting`, `running`, `failed`), `added` (its containers exist), `failure` (one of `dockerNotFound`, `dockerNotRunning`, `composeMissing`, `portInUse`, `downloadFailed`, `timeout`, `other`), `failurePort`, `message`, `since`, `connectionId`, `needsLicense`, `licenseAccepted`. `since` is when this process first saw the broker run, so it is null after a restart until the next read. The enums go through `src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerState.cs#Camel`: the global converter writes PascalCase.

## How it works

```mermaid
stateDiagram-v2
    notAdded --> adding: POST add
    adding --> stopped: pull, up --no-start, connection saved
    adding --> failed
    stopped --> starting: POST start
    starting --> running: start, then the broker answers
    starting --> failed
    running --> stopped: POST stop
    stopped --> notAdded: DELETE (down -v)
    running --> notAdded: DELETE (down -v)
    failed --> adding: POST add
    failed --> starting: POST start
```

- **The command.** `docker` with `compose` as its first argument and each argument apart in `ArgumentList`, no shell, standard input closed, output and error drained (`src/ServiceBusExplorer.Api/LocalBrokers/DockerComposeRunner.cs#StartInfo`). `docker` is looked for before each command in the rooted folders of PATH and, on macOS, in Docker Desktop's three folders (`#FindDocker`); a relative folder of PATH is never searched. A command past its limit, or whose caller cancelled, is killed with its process tree (`#RunComposeAsync`).
- **The arguments.** `-p <project> -f <dataPath>/local-brokers/<broker>/compose.yaml` and a constant verb: `pull`, `up --no-start`, `start`, `stop --timeout 2`, `down -v`, `ps --all --format json` (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerService.cs#RunAsync`). Two projects, `messaging-explorer-local-rabbitmq` and `messaging-explorer-local-servicebus`, so a remove is one project's `down -v` and `dev/brokers` (`messaging-explorer-brokers`) is never touched.
- **The files.** The compose files, `rabbitmq.conf`, the definitions template, `servicebus-config.json` and `haproxy.cfg` are embedded (`src/ServiceBusExplorer.Api/ServiceBusExplorer.Api.csproj#EmbeddedResource`) and written to the broker's folder before each command, overwriting (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerFiles.cs#Write`). The images are pinned by tag and digest, every port is on `127.0.0.1` (5682 and 15682, 5683), and no compose file reads a variable. `local-brokers/local-brokers.json` holds which brokers were added and when the license was accepted, no secret (`#LocalBrokerSettings`).
- **Nothing until Add.** The state runs no command while no broker is added; once one is, it reads each added broker that no operation holds with `ps` within five seconds (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerService.cs#ViewAsync`). Nothing runs at start-up.
- **One operation per broker.** The claim is taken under one lock (`#BeginAdd`, `#BeginStart`); add and start run on a token of the service, never the request's, which ends at the 202.
- **Start.** `start` within two minutes, then the probe until the broker answers within the same two minutes (`#StartAsync`). The probe sends the AMQP header and wants one byte back (`src/ServiceBusExplorer.Api/LocalBrokers/DockerComposeRunner.cs#BrokerAnswersAsync`): a port Docker's proxy accepted before the broker is up closes without one.
- **The password.** 32 letters and digits from `RandomNumberGenerator`, made at each add (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerService.cs#AddAsync`), stored as the `Password` of the connection, masked like every password ([[pages/invariants/secrets-masked-at-the-api-boundary]]), and written as the plain `password` of the user `explorer` in `definitions.json`, which RabbitMQ imports at each boot. Before a later command the file is written again from the stored connection (`#RunAsync`), so the stored connection is the one copy the app keeps. It is never on a command line and never in a log line.
- **The license.** `license.env`, read by the emulator and its database through `env_file`, holds `ACCEPT_EULA=Y` only once the acceptance is stored (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerFiles.cs#LicenseFileName`).
- **The connections.** An add saves the client `local-brokers` "Local brokers", the environment `local-brokers-development` "Development", not production, and `local-rabbitmq` or `local-servicebus`, each only when it is not there; an add of RabbitMQ again sets only the new password of the stored connection (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerService.cs#SaveConnectionAsync`). Stop and remove leave them.
- **Failures.** A closed set, each one sentence (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerState.cs#Message`). The output of a command is read only to classify (`#Classify`): a port in use is named only from the broker's own ports. The log gets the verb, the outcome, the exit code and a line count.
- **Quitting.** `ApplicationStopping` runs `StopOnShutdown` (`src/ServiceBusExplorer.Api/Program.cs#ApplicationStopping`): an add or a start under way is cancelled, and the brokers this process knows run or was starting get `stop --timeout 2`, given up after ten seconds in total (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerService.cs#StopRunningAsync`); none running, no command.

## Sharp edges

- **The shell's quit.** The shell sends SIGTERM and, five seconds later, SIGKILL on a timer it unrefs (`web-app/electron/shell-helpers.js#stopProcess`). On Linux the hook ran: with the emulator running, the API ended 4.9 s after SIGTERM and the three containers had stopped (2026-11-23). On Windows Node's `kill` ends the process without a signal, so the hook does not run there ([[pages/services/api/known-gaps]]).
- **`--timeout 2`.** compose stops the three emulator services one after the other; at 3 s each the quit took 10.1 s, at 2 s 4.9 s. The emulator and SQL Server do not stop on SIGTERM in 2 s and are killed (exit 137); their data is throwaway.
- **Docker Desktop's file sharing.** The compose files bind-mount files of the data folder. On Docker Desktop a data folder outside the shared folders makes `start` fail with "mounts denied", reported as `other`: seen on 2026-11-23 with a data folder under `/tmp`. The default data folder is under the user's home, which Docker Desktop shares.
- **A failure stays.** A failed operation keeps the broker `failed` until the next one, even when `ps` says its containers run (a start that timed out leaves them running).
- **`15682` contains `5682`.** The port is matched with no digit on either side (`src/ServiceBusExplorer.Api/LocalBrokers/LocalBrokerState.cs#Classify`).

## Tests

- `src/ServiceBusExplorer.Api.Tests/LocalBrokerCommandTests.cs#The_command_is_docker_compose_with_fixed_arguments_and_no_text_of_a_request`: a `docker` script records its argv through the whole API.
- The subprocess failing: `#A_docker_that_is_not_there_is_reported_as_not_found`, `#A_command_that_fails_answers_its_exit_code_and_its_lines_for_the_classification_only`, `#A_command_that_never_ends_is_killed_at_its_limit`, `#The_caller_token_stops_a_command_and_kills_it`; the probe: `#A_port_answers_only_when_something_writes_back`.
- `src/ServiceBusExplorer.Api.Tests/LocalBrokerFilesTests.cs#The_compose_files_pin_each_image_by_tag_and_digest_publish_on_loopback_only_and_read_no_variable` and the other tests of that file.
- `src/ServiceBusExplorer.Api.Tests/LocalBrokerServiceTests.cs#Nothing_is_asked_of_Docker_until_a_broker_is_added`, `#Add_pulls_the_images_creates_the_containers_without_starting_them_and_adds_the_connection`, `#Start_and_stop`, `#Remove`, `#Without_Docker`, `#The_emulator_is_refused_without_the_acceptance`, `#Failures_are_fixed_sentences`, `#A_second_operation_while_adding_or_starting_is_refused`.
- `src/ServiceBusExplorer.Api.Tests/LocalBrokerRouteTests.cs#Each_route_answers_401_without_the_key`, `#A_broker_name_other_than_servicebus_or_rabbitmq_is_404_before_any_command`, `#The_state_answers_the_JSON_the_web_app_reads`.
- `src/ServiceBusExplorer.Api.Tests/LocalBrokerMaskingTests.cs#The_generated_password_is_never_answered_never_logged_and_never_on_a_command_line`.
- `src/ServiceBusExplorer.Api.Tests/LocalBrokerShutdownTests.cs#Quitting_stops_what_runs_within_ten_seconds`, `#Quitting_runs_nothing_when_nothing_runs`, `#A_stop_at_quit_that_does_not_end_is_given_up_at_the_limit`.

The unit tests reach Docker only through a fake (`src/ServiceBusExplorer.Api.Tests/LocalBrokerCommandTests.cs#FakeDocker`) or a shell script named `docker`; no test starts a container. The run against real Docker was by hand, on Linux, on 2026-11-23.
