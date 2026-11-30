---
title: "Api: Monitoring history"
version: "1.5"
date: 2026-11-25
changes: "v1.5: purge count from the last poll, hour totals, a delete forgets the session. v1.4: auto resubmit is a kind. Earlier: [[pages/history/api]]"
page_type: service
status: active
description: "Read when a change touches src/ServiceBusExplorer.Api/History/, HistoryController, the api/history routes, history.db, history.json, the hourly prune, or what Clear all data deletes."
source:
  - src/ServiceBusExplorer.Api/History/
  - src/ServiceBusExplorer.Api/Controllers/HistoryController.cs
  - src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs
  - src/ServiceBusExplorer.Api/Program.cs
  - src/ServiceBusExplorer.Api/ServiceBusExplorer.Api.csproj
  - src/ServiceBusExplorer.Api.Tests/HistoryTests.cs
  - src/ServiceBusExplorer.Api.Tests/HistoryRecordingTests.cs
  - context/pages/roadmap/settings-data-and-updates.md
  - chat
reliability: high
---

# Api: Monitoring history

One topic of [[pages/services/api|Api]]; the map lists the others. The optional history behind Monitoring that [[pages/roadmap/settings-data-and-updates]] plans, row 2 of its order: the setting, the file and its deletion. [[pages/services/web-app/features-settings-history]] calls the routes.

Operations are recorded by a filter, below; the count reading of each poll and the 24 hours read from them are on [[pages/services/api/history-readings]].

## What is recorded

`HistoryOperationFilter`, a filter on every controller action (`src/ServiceBusExplorer.Api/History/HistoryOperationFilter.cs#HistoryOperationFilter`), records an operation after the action ran, so no controller changed. It acts only on the queue and topic actions in `src/ServiceBusExplorer.Api/History/HistoryOperationFilter.cs#Actions`, and only when the answer is a success.

| Kind | Routes | Messages | Left behind |
|---|---|---|---|
| `resubmit`, or `auto resubmit` when the request says `Automatic` | the resubmit batches and the resubmit of one message | `SuccessCount`, or 1 | `FailureCount`, with how many of them are possible duplicates |
| `delete` | the three delete batches | the same | the same |
| `move` | the two move batches | the same | the same |
| `purge` | the two purges | what the last Monitoring poll of this connection counted there, with no call to the broker; null when the provider gives no counts or no poll listed it | 0 |
| `send` | one message, and a batch | 1, or the count the provider accepted | the messages asked for less the ones accepted |

The entity is the queue, or `topic / subscription`, followed by `(dead-letter)` or `(transfer dead-letter)`, and for a move by `to <target queue>`. The connection is the name of the connected one. Nothing of a body, a property, a message id or the text of a failure is read. The deferred batches, the dead-letter and defer batches of active messages and a receive are not recorded.

**Not recorded: what an assistant does through the MCP server.** Its tools call the shared helpers of the controllers or the provider, not the routes, so the filter never sees them; they are listed in the activity of [[pages/services/api/mcp-server]], and the screen says so. Owed in [[pages/roadmap/followups]].

**It never changes an operation.** The record is made after the action answered; any exception while recording is logged by its type and the answer goes out as it was. An operation the broker refused records nothing, so a batch that failed halfway leaves no row.

**The session.** The newest 100 operations and the hour totals are also kept in memory, so Monitoring covers the session with the history off. A delete or turning it off forgets them too.

**One run, one row.** Calls of one kind on one entity of one connection, each starting within a minute of the end of the one before, read as one operation from the earliest start to the last end: an automatic resubmit sends many batches. Two runs by hand inside that minute read as one. They are joined when recorded, in memory and in the file, where the newest row of that connection, kind and entity is updated in place (`src/ServiceBusExplorer.Api/History/HistoryStore.cs#Append`), so a run of any length is one row. A run with a call that was not counted has no count.

## Where it lives

In the Api project, in `src/ServiceBusExplorer.Api/History/`, not in Core as the plan first said: only the API reads or writes the history, and Core gains no SQLite. The one new dependency is `Microsoft.Data.Sqlite` in `src/ServiceBusExplorer.Api/ServiceBusExplorer.Api.csproj`.

## The setting

`history.json` in the data path holds `Enabled` and `KeepDays` (`src/ServiceBusExplorer.Api/History/HistoryService.cs#HistorySettings`). It is off until the user turns it on; an absent file, an unreadable one or one that names a period not offered is the default, off with 7 days (`src/ServiceBusExplorer.Api/History/HistoryService.cs#Load`). The periods are 1, 7, 30 and 90 days (`src/ServiceBusExplorer.Api/History/HistoryService.cs#Periods`). It holds no secret.

With the setting off, `Record` and `Prune` do not call the store, so nothing is written to disk (`src/ServiceBusExplorer.Api/History/HistoryService.cs#Record`). Turning it off deletes the history before the setting is stored (`src/ServiceBusExplorer.Api/History/HistoryService.cs#Change`).

## The file

`history.db` in the data path, a SQLite file opened and closed for each call, with no pool, so the file can be deleted (`src/ServiceBusExplorer.Api/History/HistoryStore.cs#SqliteHistoryStore`). It is created by the first append, never by a read, a prune or a trim. Three tables:

| Table | Columns |
|---|---|
| `operations` | `at`, `connection`, `kind`, `entity`, `count`, `left_behind`, `possible_duplicates`, `duration_ms` |
| `count_readings` | `at`, `connection` (its id), `active`, `dead_letter`, `acknowledged`, `queues` (unused) |
| `operation_hours` | `at` (the hour), `kind`, `count`, `left_behind` |

Times are Unix milliseconds; an older file is migrated at its first open ([[pages/services/api/history-readings]]). No column and no record member holds a body, a property, a connection string, a password or a key. Names of connections and entities are stored; the screen says so.

## The bound

- **By the period.** `HistoryCleanupService` prunes when the API starts and once an hour (`src/ServiceBusExplorer.Api/History/HistoryService.cs#HistoryCleanupService`): records older than the period are deleted.
- **By a ceiling.** After that the file is trimmed to 200 MB (`src/ServiceBusExplorer.Api/History/HistoryService.cs#MaxBytes`): the oldest quarter of each table goes, then a `VACUUM`, until it is under (`src/ServiceBusExplorer.Api/History/HistoryStore.cs#Trim`).

A change of the setting prunes at once.

## The routes

All behind the key, like every route ([[pages/invariants/local-authenticated-api]]).

| Route | Answers |
|---|---|
| `GET api/history` | `{ enabled, keepDays, file, sizeBytes, oldestRecord, operations, countReadings }`; `file` is the full path, as the path of the connections file is shown |
| `PUT api/history/settings` with `{ enabled, keepDays }` | The same state; 400 `Keep the history for 1, 7, 30 or 90 days.` for another period |
| `DELETE api/history` | 204; every record is deleted and the setting stays |
| `GET api/history/operations` | `{ enabled, operations, totals }`: `totals` is `{ kind, count, leftBehind }` per kind over the 24 clock hours of the chart, each call in the hour it ran (`src/ServiceBusExplorer.Api/History/HistoryService.cs#Totals`), an uncounted one adding none; `operations` is the newest 100 operations, newest first, each `{ at, connection, kind, entity, count, leftBehind, possibleDuplicates, durationMs }`; from the file with the setting on, from the session with it off |

`DELETE api/connections/clear-all` also deletes the history and answers `historyDeleted`. When the history cannot be deleted the connections are cleared all the same, the answer is still 200, `historyDeleted` is false and the message ends with "The Monitoring history could not be deleted." (`src/ServiceBusExplorer.Api/Controllers/ConnectionsController.cs#ClearAllData`).

## Failures

Any exception of the store or of the file, whatever its type, is caught in `HistoryService`, logged with the type of the exception only, and answered as null or false; it is never thrown to a caller, so a record that cannot be written will not change the answer of an operation (`src/ServiceBusExplorer.Api/History/HistoryService.cs#Try`). The controller turns it into 500 with one fixed sentence per route (`src/ServiceBusExplorer.Api/Controllers/HistoryController.cs#ReadFailed`). A prune that fails does not end the hourly loop.

## Tests

In `src/ServiceBusExplorer.Api.Tests/HistoryTests.cs`, and for the record of operations in `src/ServiceBusExplorer.Api.Tests/HistoryRecordingTests.cs`: each route with its kind, entity and numbers (`#Each_operation_the_API_answered_is_recorded_once_with_its_kind_entity_and_numbers`), a sentinel in the body, the properties, the ids and the failure texts that reaches neither the file nor the answer (`#Nothing_of_a_message_or_of_a_failure_reaches_the_file_or_the_answer`), a history that cannot be written (`#A_history_that_cannot_be_written_leaves_the_answer_of_the_operation_as_it_is`), a refused operation (`#An_operation_the_broker_refused_records_nothing`), the session (`#With_the_history_off_the_operation_is_kept_for_the_session_only_and_nothing_is_written`), the runs (`#Calls_of_one_kind_on_one_entity_less_than_a_minute_apart_are_one_operation_from_the_first_start_to_the_last_end`, `#A_run_of_many_thousand_calls_is_one_operation_with_every_message_counted`), a connections file that cannot be read (`#A_connection_name_that_cannot_be_read_leaves_the_answer_of_the_operation_as_it_is_and_records_nothing`) and the key (`#The_operations_route_answers_401_without_the_key_and_500_with_a_fixed_sentence_when_the_history_cannot_be_read`).

| What | Test |
|---|---|
| Off by default, no file | `#It_is_off_by_default_and_no_history_file_exists`, `#It_is_off_by_default_with_seven_days_and_touches_no_file` |
| Nothing written with it off | `#With_it_off_nothing_is_recorded_and_nothing_is_pruned`, `#The_setting_is_stored_the_history_is_recorded_only_with_it_on_and_deleted_on_request_and_when_it_is_turned_off` |
| The periods | `#A_period_that_is_not_offered_is_400_with_the_fixed_sentence`, `#A_prune_deletes_what_is_older_than_the_period_and_trims_to_the_ceiling` |
| The prune at start and hourly | `#It_prunes_when_it_starts_and_once_an_hour_and_a_prune_that_fails_does_not_end_it`, `#With_the_setting_off_it_touches_nothing` |
| Turning off and Delete now | `#Turning_it_off_deletes_the_history`, `#Delete_now_deletes_every_record_and_keeps_the_setting_on` |
| Clear all data | `#Clear_all_data_deletes_the_history_too`, `#Clear_all_data_still_clears_the_connections_when_the_history_cannot_be_deleted_and_says_so` |
| No place for a secret or a message | `#The_file_holds_the_names_and_the_numbers_and_has_no_place_for_a_body_a_property_a_connection_string_a_password_or_a_key` |
| The ceiling | `#A_file_over_the_ceiling_loses_its_oldest_records_until_it_is_under_it_and_keeps_the_newest`, `#A_file_under_the_ceiling_loses_nothing` |
| Where the call fails | `#A_file_that_is_not_a_history_throws_to_the_caller`, `#A_store_that_fails_is_answered_as_a_failure_logged_by_its_type_only_and_never_thrown`, `#A_setting_that_cannot_be_saved_is_answered_as_a_failure_and_stays_as_it_was`, `#A_store_that_fails_answers_500_with_a_fixed_sentence_and_nothing_of_the_failure` |
| The key | `#Each_route_answers_401_without_the_key_and_changes_nothing` |

## Not verified

- A real broker: the record is proven with a provider that answers what the test tells it.

- The packaged app on Windows and macOS: the native SQLite library was published and run on Linux only.
- A file near the ceiling: the trim is proven on a small file with a small ceiling, not at 200 MB.
