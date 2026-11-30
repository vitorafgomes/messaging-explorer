---
title: "Web App: The Monitoring history row of Settings"
version: "1.0"
date: 2026-11-24
changes: "v1.0: first version, the row and its block built from the Settings artboard over the three routes of the API"
page_type: service
status: active
description: "Read when a change touches the row Monitoring history of Settings, Data, HistoryService of the web app, or the sentence of Clear all data."
source:
  - web-app/src/app/features/settings/history.service.ts
  - web-app/src/app/features/settings/settings-history.component.ts
  - web-app/src/app/features/settings/settings-history.component.html
  - web-app/src/app/features/settings/settings.component.html
  - web-app/e2e/settings.e2e.ts
  - context/prototypes/web-app/Settings.dc.html
  - chat
reliability: high
---

# Web App: The Monitoring history row of Settings

One topic of [[pages/services/web-app|Web App]]; the map lists the others. The row "Monitoring history" of the Data group of Settings, as `context/prototypes/web-app/Settings.dc.html` draws it, over the three routes of [[pages/services/api/history]]. It is a component of its own, `app-settings-history`, placed between "Move connections" and the danger zone (`web-app/src/app/features/settings/settings-history.component.ts#SettingsHistoryComponent`). It exists only while the Data group is open, so nothing is asked of the API while the group is closed.

## What it draws

- **Off.** The label "Monitoring history", the box "Keep a history on this computer", unticked, and the note that starts "Off unless you turn it on.". Nothing else.
- **On.** Under it, "Keep it for" with "1 day", "7 days", "30 days" and "90 days" in the toggle group the Updates channel uses, and "Anything older is deleted when the app starts and once an hour while it runs."; then "History file" with the path the API answered, what the file holds, the lines "Stored:" and "Never stored:", and "Delete history now".
- **What the file holds** (`web-app/src/app/features/settings/settings-history.component.ts#holds`): "3.2 MB, oldest record Nov 9, 2026, 1,214 operations and 2,016 count readings.", with a singular for one, and "No record yet." for a history with no record.

## What it does

| Action | Outcome |
|---|---|
| Tick the box | `PUT history/settings` with the period shown; the block appears from the answer |
| Untick it with no record | The same call with `enabled: false`, at once |
| Untick it while it holds records | The shared confirm dialog first, "Turn the Monitoring history off?", saying how many records are deleted; Cancel sends nothing |
| Choose a period | The call with that period; the one already stored sends nothing |
| Delete history now | The shared confirm dialog first; then `DELETE history` and the state is read again; the setting stays on |

The box and the toggle show what the API last answered, not what was clicked: a change that fails leaves them as they were. While a call is not answered the controls wait (`web-app/src/app/features/settings/settings-history.component.ts#send`).

## Failures

One sentence each, followed by the API's own sentence, or by the status or "did not answer" when it sent none (`web-app/src/app/features/settings/settings-local-brokers.component.ts#sentence`): "The Monitoring history setting could not be read." with Retry; "The setting was not changed."; "The period was not changed."; "The history was not deleted.". An API that answers 404 for the route lacks the feature and the row is not drawn.

## Clear all data

The row of the danger zone and its dialog say the history goes too: "Deletes every saved connection, client and environment, and the Monitoring history, from this computer." (`web-app/src/app/features/settings/clear-all-data-dialog.component.ts#ClearAllDataDialogComponent`).

## Where the app differs from the drawing

- The period is a Material toggle group, which marks the chosen one with `aria-checked`; the drawing has `aria-pressed` on four buttons.
- Turning the history off and Delete history now ask first; the drawing shows no dialog.

## Tests

`web-app/src/app/features/settings/settings-history.component.spec.ts` asserts each element above by its exact words, each action and each failure; `web-app/src/app/features/settings/history.service.spec.ts` the three calls and the 404; `web-app/e2e/settings.e2e.ts#Data keeps a Monitoring history only once the box is ticked, and then shows the period and the file` the row in the running app, with the routes faked.
