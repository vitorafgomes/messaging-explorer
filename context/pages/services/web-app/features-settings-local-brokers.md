---
title: "Web App: The group Local test brokers of Settings"
version: "1.0"
date: 2026-11-24
changes: "v1.0: first version, the group built from the Settings artboard over the five routes of the API"
page_type: service
status: active
description: "Read when a change touches the group Local test brokers of Settings, LocalBrokersService, the polling of api/local-brokers, or the links to Docker's install pages and the emulator's license."
source:
  - web-app/src/app/features/settings/local-brokers.service.ts
  - web-app/src/app/features/settings/settings-local-brokers.component.ts
  - web-app/src/app/features/settings/settings-local-brokers.component.html
  - web-app/src/app/features/settings/settings.component.ts
  - web-app/e2e/local-brokers.e2e.ts
  - context/prototypes/web-app/Settings.dc.html
  - context/pages/decisions/0009-local-test-brokers-in-docker.md
  - chat
reliability: high
---

# Web App: The group Local test brokers of Settings

One topic of [[pages/services/web-app|Web App]]; the map lists the others. The group adds, starts, stops and removes the local RabbitMQ and Azure Service Bus emulator that [[pages/decisions/0009-local-test-brokers-in-docker]] decides, through the five routes of [[pages/services/api/local-brokers]]. It is drawn as the section "Local test brokers" of `context/prototypes/web-app/Settings.dc.html`, between MCP server and Developer, without the artboard's "Design, not built" mark.

## How it works

- **The calls.** `LocalBrokersService` reaches the routes through `ApiService`, so each carries the key (`web-app/src/app/features/settings/local-brokers.service.ts#LocalBrokersService`). An add of the emulator sends `{ "licenseAccepted": true }`, an add of RabbitMQ, a start and a stop send no body (`#add`). A 404 on the state answers null: the API lacks the feature (`#load`).
- **Closed asks nothing.** The group starts closed like the other groups of Settings and is kept open under `settings-open-groups` as `brokers` (`web-app/src/app/features/settings/settings.component.ts#GROUPS`). Each opening reads `GET api/local-brokers` once; while closed nothing is read (`web-app/src/app/features/settings/settings-local-brokers.component.ts#SettingsLocalBrokersComponent`).
- **Polling.** While the group is open and a broker is `adding` or `starting`, the state is read every 2 seconds; it stops when none is, when the group closes and when the component is destroyed (`#busy`). No operation answers the state (202 or 204), so a successful operation reads it once, which shows the row under way and starts the polling (`#run`).
- **The rows.** Azure Service Bus, then RabbitMQ, each with its status, what it is and the buttons of its state, in the artboard's words (`#row`). The connection named in a status is the `name` the API sends, the name of the connection it adds. Running shows the time the API first saw it run, `HH:mm`, or "Running." when `since` is null after a restart of the API.
- **The license.** While the emulator is not added and the API has not stored an acceptance, the row asks for the checkbox and Add stays disabled until it is ticked. Once the API stored it, the checkbox is not shown again: unticking it could not withdraw an acceptance already stored.
- **A failure.** The panel `role="alert"` says "It did not start." and the `message` of the API, a fixed sentence. The API says whether a failed broker was added (`added`): when it was not, the row reads "Not added." and Try again adds again; when it was, "Added, stopped.", Try again starts again, and Remove is offered (`web-app/src/app/features/settings/settings-local-brokers.component.spec.ts#whether a failed broker was added is what the API says, not what this screen sent`).
- **Docker.** The row shows only once the API asked Docker (`docker` is not `notAsked`). Without Docker it says so, warns that the brokers run only in Docker, and links to Docker's install page for the system the shell reports (`window.electronAPI.platform`: Windows, macOS, Linux), or to Docker's general page in a browser (`web-app/src/app/features/settings/settings-local-brokers.component.ts#installDockerUrl`).
- **Remove** asks first with the shared confirm dialog, which says that the containers and the data go and the connection and the images stay; only Confirm sends the `DELETE` (`#remove`). Remove sits at the far end of the row in the error colour, apart from Start, as [[pages/conventions/ui]] asks of a destructive action; the artboard draws them side by side.
- **Open in Connections** is a router link to `/connections`. The Connections screen reads the connections each time it opens (`web-app/src/app/features/connections/connections.component.ts#loadData`) and nothing caches them, so a connection added here shows there without a restart.
- **Errors.** A read that fails is an alert with Retry in the group, and opens the group when it was closed; that opening does not read again. An operation that fails shows its sentence in its row, which keeps what the API last said. The text shown is the API's `message`, or "The local API answered N." or "The local API of this app did not answer."; never the text of an exception (`sentence` in `web-app/src/app/features/settings/settings-local-brokers.component.ts`). An API without the feature shows no group once it answered 404; until the group is first opened its name shows. While an operation is being sent the buttons of that broker are disabled, so a second click sends nothing, and the sentence of a failed operation goes once that broker is read in another state (`web-app/src/app/features/settings/settings-local-brokers.component.spec.ts#a second click while an operation is being sent sends nothing, and the buttons of that row wait for the answer`, `#the sentence of an operation that failed goes when the broker is read in another state`). A reading that fails while a broker is adding does not end the readings (`#a reading that fails while a broker is adding does not end the readings: the next one is made and shown`).

## Tests

- `web-app/src/app/features/settings/local-brokers.service.spec.ts#reaches the five routes of the contract, with the license accepted only when the user ticked it and no body for RabbitMQ`.
- `web-app/src/app/features/settings/settings-local-brokers.component.spec.ts#the group starts closed and asks nothing of the API until it is opened`, `#a broker not added offers Add, and the Service Bus only after its license is accepted`, `#each state shows its words and its buttons`, `#a failure shows the sentence of the API and Try again`, `#Docker is named only after it was asked, and without it the group says how to install it`, `#the footer and the two links`, `#Remove deletes only after the confirmation`, `#Open in Connections goes to the Connections screen`, `#the state is read every 2 seconds only while a broker is adding or starting`, `#a read that fails is an error with Retry and opens the group`, `#an operation that fails shows its sentence in its row`, `#an API without the feature shows no group`.
- `web-app/src/app/features/settings/settings.component.spec.ts#Local test brokers sits between the MCP server and Developer, starts closed, and is kept open under the one key`.
- `web-app/e2e/local-brokers.e2e.ts` walks RabbitMQ from not added to running and back to not added, and the state without Docker, against `page.route` on `**/api/local-brokers**`: no test adds, starts or removes a real container.
