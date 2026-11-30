---
title: "Roadmap"
version: "1.0"
date: 2026-11-13
updated: 2026-11-13
changes: "v1.0: the entries of this area moved out of the context index"
page_type: index
status: active
description: "The pages of the roadmap area, one line each."
source:
  - context/index.md
reliability: high
---

# Roadmap

Initiatives, the backlog, audits and the follow-ups tracker.

- [[pages/roadmap/after-2-5-0|After 2.5.0: the order of work]] - What is built after the 2.5.0 release on one branch, in order: the MCP server first, then what the last round left open, safety, the errors a user sees, features, performance and the release.
- [[pages/roadmap/product-backlog|Product backlog]] - The features the owner asked for that are not built yet, checked against the code.
- [[pages/roadmap/azure-service-bus-administration|Azure Service Bus: administer the entity]] - What exists and what to build, per layer, for twelve capabilities: edit entities, rules, status, definitions export, counts, sessions, scheduled and deferred messages, transfer dead-letter, batch send.
- [[pages/roadmap/azure-event-hubs-and-event-grid|Azure Event Hubs and Azure Event Grid]] - The next version: the three Microsoft products as one family, sign-in and discovery, what to build for each, the decision the provider abstraction needs, and what can be tested in containers.
- [[pages/roadmap/rabbitmq-messaging-scenarios|RabbitMQ: the eight tutorial scenarios]] - What each of the six queue tutorials and the two stream tutorials builds, what the app shows for it today and whether that is right, how to represent it, streams in depth, and the plan of 61 tests.
- [[pages/roadmap/ui-material-migration|UI: finish the move to Angular Material]] - End-to-end tests with screenshots first, then the queue panel at the subscription's level, safer destructive actions, Material screen by screen, and Bootstrap removed.
- [[pages/roadmap/ui-review-2026-11|UI review, November 2026]] - The macOS window findings (inferred from code), the prioritized list of what to improve per screen, and where the prototype departs from the UI convention.
- [[pages/roadmap/prototype-coverage-2026-11-14|Prototype coverage, 2026-11-14]] - 765 of 802 artboard rows built, and what is left.
- [[pages/roadmap/tests-of-everything|Tests of everything]] - Four phases: the providers against real brokers in Docker, every controller, the web app where it acts on messages, the packaged app.
- [[pages/roadmap/code-audit-2026-11|Code audit, November 2026]] - The line-by-line bug hunt of the back end and the front end: findings by area and severity, improvements, and where to start.
- [[pages/roadmap/improvement-plan|Improvement plan]] - The order of work in seven phases: land what is open, gates that tell the truth, message and secret safety, a release that works on three systems, dependencies, the API boundary, tests and structure.
- [[pages/roadmap/rabbitmq-and-service-bus-completion|RabbitMQ and Azure Service Bus: what is left]] - Ten phases, in order, that close the two brokers: what each needs from the owner, what proves it and what stays out.
- [[pages/roadmap/several-connections|Several connections open at the same time]] - Everything that assumes one connected broker, the order to change it in and the tests each step starts with; nothing built.
- [[pages/roadmap/settings-data-and-updates|Settings: a version picker and a Monitoring history]] - Choosing which version to install, with its notes and an agreement, and an optional history behind Monitoring kept for a period the user sets: what to build, the order and the open decisions.
- [[pages/roadmap/followups|Follow-ups]] - The tracker of known gaps, by risk, and the owner decisions pending.
