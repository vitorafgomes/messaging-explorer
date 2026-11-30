---
title: "ADR 0010 - Several connections open at the same time"
version: "1.0"
date: 2026-11-25
changes: "2026-11-26: accepted by the owner, the four choices as proposed. Initial ADR draft, proposed"
page_type: adr
status: accepted
description: "The API holds one open provider per connected connection, and every request names the connection it acts on; a request that names none acts on the active one, and one that names a connection that is not open is refused."
supersedes: ""
superseded_by: ""
source:
  - chat
  - src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs
  - context/prototypes/web-app/Main.dc.html
  - context/prototypes/web-app/Connections.dc.html
reliability: medium
---

# ADR 0010 - Several connections open at the same time

> The app keeps more than one connection open. Every operation says which connection it acts on, and an operation never reaches a broker it did not name.

## Status

- [ ] Proposed
- [x] Accepted
- [ ] Deprecated / superseded

## Context

The owner asked on 2026-11-25 whether more than one connection can be open at the same time, with Entities showing and hiding each. The idea is drawn, not built, as the states `severalConnected` of `context/prototypes/web-app/Connections.dc.html` and `severalConnections` of `context/prototypes/web-app/Main.dc.html`, shown by the artboards `SeveralConnections.dc.html` and `SeveralEntities.dc.html`.

Today the API holds one provider in one static slot (the field `_currentProvider` of `ConnectionsController`, replaced by `src/ServiceBusExplorer.Api/Connections/ProviderRegistry.cs#ProviderRegistry` on 2026-11-26). Connecting replaces it. The controllers of queues, topics, sessions and the namespace, the Monitoring poll, the history filter and the MCP tools all read that slot; twelve files do. The web app sends no connection with a request: the API acts on whatever is connected.

That last fact is the risk. With two brokers open, a request that does not say which one it means can purge, delete or resubmit on the wrong one, and one of them is usually production. The owner said on 2026-11-25: "nao podemos correr o risco de naca quebrar".

Not read: how much memory and how many sockets an open provider of each kind holds; what the Azure SDK does with several clients signed in as different identities.

## Decision

**The API holds a set of open providers,** one per connected connection, keyed by the id of the stored connection, and it still names one of them the active one. Connecting adds to the set; disconnecting closes one; the existing disconnect closes the active one, as today. Until the web app can show several, a connect closes the others as it always did, and adds only when the request says `keepOthers=true` (step 1, 2026-11-26). Any mix of brokers is open at once: the owner's example on 2026-11-25 is four connections to one kind of broker and two to the other. Nothing is one per kind, and what a connection can do is read from that connection, never from a current one. At most ten are open at once; an eleventh connect is refused with a sentence.

**Every request names its connection** in a header, `X-Connection-Id`, which `ApiService` attaches from an argument each call passes. A request with no header acts on the active connection, which is what every caller does today, so nothing that exists changes until it is moved. A request that names a connection that is not open is refused with 409 and a fixed sentence. It never falls back to another connection.

**The web app passes the connection explicitly,** from the entity the user acts on down to the service call. It never reads "the current connection" at the moment of the call: a dialog opened on a queue of one connection keeps that connection until it closes, whatever the user selects meanwhile. Every confirmation names the connection and its environment, as the artboard draws.

**A move stays inside one connection.** The target queue is a queue of the same broker. Moving between connections is not part of this decision.

**Entities** shows one block per open connection, with its environment and its broker, and an eye that hides or shows its entities without disconnecting it. What is hidden is remembered per connection on this computer.

**Monitoring** polls every open connection, each with its own counts, failures and history readings, and the screen shows one connection at a time, chosen on the screen. The poll of one connection never waits for another.

**The MCP server** keeps acting on one connection at a time, the active one, with the levels and the questions it has today. An assistant does not choose among open connections in this decision.

**The record of what the app did** takes the connection of the request, not the active one.

**Order of building,** each a pull request that changes nothing by itself: the set of providers and the header in the API, with every existing caller still on the active connection; the web services passing the connection; the Connections screen; the Entities blocks; Monitoring per connection.

The inventory of what assumes one connection, and the steps in full, are on [[pages/roadmap/several-connections]].

## Consequences

- **Better:** two environments side by side, with no disconnect between a look at one and a look at the other.
- **Worse:** every route and every service call gains a parameter; a call that forgets it acts on the active connection, which is the defect this decision exists to prevent, so a test per controller asserts the provider it reached.
- **Worse:** one poll per open connection: more reads of each broker, and more memory.
- **Neutral but noteworthy:** the static slot is the known obstacle to testing the controllers ([[pages/services/api/controllers]]); this replaces it with a registered service.

## Alternatives considered

- **The connection in the path** (`api/connections/{id}/queues/...`). As safe as the header and visible in a log, but it changes every route the app, the tests and the pages name. Rejected for the size of the change; the header carries the same guarantee.
- **The web app keeps a current connection and the API follows it.** Rejected: a call sent for one connection after the user selected another would act on the wrong broker.
- **One window per connection.** No change to the API beyond one process per window. Rejected: it does not give one tree with every connection, which is what was asked.

## What the owner settled

On 2026-11-26 the four choices this record proposed were put to the owner, who answered "sim" and changed none: at most ten open at once, of any mix of brokers; Monitoring shows one connection at a time, chosen on the screen; the MCP server stays on the active connection for now; a move between two connections stays out.

Changed by the owner on 2026-11-26, after trying two open connections: Monitoring and the bell see every open connection, not one at a time. Monitoring lists the totals of each and still draws its tables for the one the app works on.

Left open: two Azure sign-ins of different tenants at the same moment were not tested, and only the owner can run that against real tenants.

## Enforcement

To be written with the build: a test per controller in which two providers are open and the request names one, asserting the other was never called; a test in which the named connection is not open, asserting 409 and that no provider was called; an end-to-end test with the two brokers of `dev/brokers` open at once.
