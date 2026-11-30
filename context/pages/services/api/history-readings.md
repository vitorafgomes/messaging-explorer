---
title: "Api: Monitoring history, count readings and the 24 hours"
version: "1.1"
date: 2026-11-25
changes: "v1.1: a reading holds what was acknowledged since the poll before, counted queue by queue; the app's hours come from hour totals of each call. v1.0: first version, a reading per poll and the route of the 24 hours"
page_type: service
status: active
description: "Read when a change touches the count reading the monitoring poll records, HistoryService.Hours, the api/history/hours route or the readings kept for the session."
source:
  - src/ServiceBusExplorer.Api/History/HistoryService.cs
  - src/ServiceBusExplorer.Api/History/HistoryStore.cs
  - src/ServiceBusExplorer.Api/Monitoring/MonitoringBackgroundService.cs
  - src/ServiceBusExplorer.Api/Controllers/HistoryController.cs
  - src/ServiceBusExplorer.Api.Tests/HistoryRecordingTests.cs
  - src/ServiceBusExplorer.Api.Tests/MonitoringBackgroundServiceTests.cs
  - context/pages/roadmap/settings-data-and-updates.md
  - chat
reliability: high
---

# Api: Monitoring history, count readings and the 24 hours

One topic of [[pages/services/api|Api]]; the map lists the others. Row 5 of [[pages/roadmap/settings-data-and-updates]]: what the chart per hour of Monitoring is drawn from. The setting, the file and the record of operations are on [[pages/services/api/history]].

## One reading per poll

Each monitoring poll that stored a snapshot records one reading (`src/ServiceBusExplorer.Api/Monitoring/MonitoringBackgroundService.cs#RunCycleAsync`): the time of the snapshot, the id of the connected connection, the active and the dead-letter messages of every queue and subscription added up, and what the broker acknowledged since the poll before, counted queue by queue (`src/ServiceBusExplorer.Api/Monitoring/MonitoringBackgroundService.cs#Since`): the difference of each queue both polls listed, all a queue shows when its count fell, nothing for a queue only one poll listed. It is null for a broker that does not count it ([[pages/services/api/monitoring]]) and for the first poll of a connection. A poll that failed records none. It is one row per poll, never one per entity: at the floor of 30 seconds that is 2,880 rows a day in all, since only the connected connection is polled.

The reading is kept in memory for the session, for 25 hours, whatever the setting says, and written to the table `count_readings` only with the setting on (`src/ServiceBusExplorer.Api/History/HistoryService.cs#Record`). A failure to write is logged by its type and changes nothing of the poll.

## The 24 hours

`GET api/history/hours`, behind the key, answers `{ enabled, hours }`: 24 entries, oldest first, the last one the current hour, each `{ start, broker, app }` (`src/ServiceBusExplorer.Api/History/HistoryService.cs#Hours`). It reads the file with the setting on and the session with it off; 500 with "Could not read the Monitoring history." when the file cannot be read.

- **`broker`**: what the broker of the connected connection acknowledged in that hour, the sum of what its readings in that hour counted. It is null for an hour with no such reading: the app was closed, the broker does not count, or the history did not exist yet.
- **`app`**: the messages this app resubmitted (automatic runs included), deleted and moved in that hour, on any connection, each call in the hour it ran. A send and a purge add nothing. They come from hour totals kept per kind, the table `operation_hours` and its copy for the session, not from the joined rows of the table of operations: a run that lasts hours is counted in each of them.

A file written before 2026-11-25 held running totals as readings: the first open deletes those readings and fills the hour totals from its operations, once (`src/ServiceBusExplorer.Api/History/HistoryStore.cs#Open`).

## Not verified

- No test starts the real API and waits for a poll to see the reading written: the poll is proven with the service built by hand and a store in memory.
- A whole day of readings on disk: the tests write a handful.

## Tests

`src/ServiceBusExplorer.Api.Tests/MonitoringBackgroundServiceTests.cs#What_was_acknowledged_between_two_polls_is_counted_queue_by_queue` and `#The_second_poll_records_what_each_queue_acknowledged_since_the_first_and_a_new_connection_starts_again_with_no_number`; `src/ServiceBusExplorer.Api.Tests/HistoryTests.cs#A_file_of_the_first_layout_loses_its_readings_which_were_running_totals_keeps_its_operations_and_gains_their_hours_once`. `src/ServiceBusExplorer.Api.Tests/MonitoringBackgroundServiceTests.cs#Each_poll_that_stored_a_snapshot_records_one_reading_of_the_totals_and_a_poll_that_failed_records_none`; in `src/ServiceBusExplorer.Api.Tests/HistoryRecordingTests.cs`, each on disk and in memory: `#The_hours_are_the_last_24_ending_with_the_current_one_each_with_what_the_broker_acknowledged_in_it_and_what_this_app_did_in_it`, `#A_run_that_spans_hours_counts_each_call_in_the_hour_it_ran_and_one_that_began_before_the_24_hours_still_counts_what_it_did_inside_them`, `#A_broker_that_does_not_count_what_was_processed_has_no_number_in_any_hour`, and `#With_the_history_off_the_readings_of_the_session_older_than_a_day_are_dropped_and_the_store_is_never_called`, `#Hours_of_a_history_that_cannot_be_read_answer_null`, `#The_hours_route_answers_24_hours_of_the_connected_broker_behind_the_key_and_a_fixed_sentence_when_the_history_cannot_be_read`.
