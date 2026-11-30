---
title: "Electron Shell: IPC surface and tray"
version: "1.3"
date: 2026-11-13
updated: 2026-11-23
changes: "2026-11-23: get-package-type. Older: the history page"
page_type: service
status: active
description: "Read when a change touches an IPC channel, the preload bridge, or the tray and its connection menu."
source:
  - web-app/electron/main.js
  - web-app/electron/shell-helpers.js
  - web-app/electron/shell-helpers.test.js
  - web-app/electron/preload.js
  - web-app/package.json
  - config.json
  - .github/workflows/release.yml
  - .github/workflows/ci.yml
  - src/ServiceBusExplorer.Api/Program.cs
  - src/ServiceBusExplorer.Api/ServiceBusExplorer.Api.csproj
  - web-app/src/app/app.ts
  - web-app/src/app/core/services/api.service.ts
reliability: high
---

# Electron Shell: IPC surface and tray

One topic of [[pages/services/electron-shell|Electron Shell]]; the map lists the others.

## IPC surface

| Channel | Direction | Returns / payload | Preload API | Caller in `web-app/src` |
|---|---|---|---|---|
| `get-app-version` | invoke | `app.getVersion()` (`web-app/electron/main.js#ipcMain.handle('get-app-version', () => {`) | `getAppVersion` | `AppUpdateService.initialize` (`web-app/src/app/features/settings/app-update.service.ts#shell`) |
| `get-api-secret` | invoke | the per-launch secret (`web-app/electron/main.js#ipcMain.handle('get-api-secret', () => API_SECRET);`) | `getApiSecret` | `ApiService` (`web-app/src/app/core/services/api.service.ts#electronAPI`) |
| `get-api-port` | invoke | `apiPort` number (`web-app/electron/main.js#ipcMain.handle('get-api-port', () => apiPort);`) | `getApiPort` | `ApiService` (`web-app/src/app/core/services/api.service.ts#port`) |
| `check-for-updates` | invoke | `{status:'dev-mode'}`, `{status:'ok',version}` or `{status:'error',message}` (`web-app/electron/main.js#ipcMain.handle('check-for-updates', async () => {`) | `checkForUpdates` | `AppUpdateService.check` (`web-app/src/app/features/settings/app-update.service.ts#result`) |
| `download-update` | invoke, `{ agreed, version }` | `{status:'ok'}`; an error unless agreed, for the version found (`web-app/electron/main.js#ipcMain.handle('download-update', (event, request) =>`) | `downloadUpdate` | `AppUpdateService.download` (`web-app/src/app/features/settings/app-update.service.ts#result`) |
| `install-update` | invoke | none; stores the version, then `quitAndInstall` (`web-app/electron/main.js#ipcMain.handle('install-update'`) | `installUpdate` | `AppUpdateService.install` (`web-app/src/app/features/settings/app-update.service.ts#install`) |
| `set-update-channel` | invoke | for `latest` or `beta` only: stores and applies it, returns `{status:'ok',channel}`; anything else changes nothing and returns `{status:'error',message:'Unknown update channel'}` (`web-app/electron/main.js#ipcMain.handle('set-update-channel', (event, requested) => {`) | `setUpdateChannel` | `AppUpdateService.setChannel` (`web-app/src/app/features/settings/app-update.service.ts#result`) |
| `get-update-channel` | invoke | stored channel, `latest` when the stored value is not a known channel (`web-app/electron/main.js#ipcMain.handle('get-update-channel', () => {`) | `getUpdateChannel` | `AppUpdateService.initialize` (`web-app/src/app/features/settings/app-update.service.ts#shell`) |
| `get-self-update-blocker` | invoke | `'macos-unsigned'`, `'windows-portable'`, `'linux-package'` or null, from `selfUpdateBlocker` with the package type; read-only, no argument (`web-app/electron/main.js#ipcMain.handle('get-self-update-blocker'`); added 2026-11-13 | `getSelfUpdateBlocker` | `AppUpdateService.initialize` (`web-app/src/app/features/settings/app-update.service.ts#shell`) |
| `get-package-type` | invoke | `'deb'`, `'appimage'` or null, from `packageKind` and the type read at start; read-only, no argument (`web-app/electron/main.js#ipcMain.handle('get-package-type'`); added 2026-11-23 | `getPackageType` | `AppUpdateService.initialize` |
| `list-update-versions` | invoke | the versions of the stored channel, read from the release page of this repository at a fixed address: `{status:'ok',channel,versions}` or `{status:'error',message}` with a fixed sentence; takes no argument, so the page names no address, repository or channel (`web-app/electron/main.js#ipcMain.handle('list-update-versions'`, `web-app/electron/shell-helpers.js#readUpdateVersions`, `web-app/electron/preload.test.js#listUpdateVersions reads the list-update-versions channel and sends no argument, so the renderer cannot name an address or a repository`); added 2026-11-16 | `listUpdateVersions` | `AppUpdateService.loadVersions` (`web-app/src/app/features/settings/app-update.service.ts#loadVersions`) |
| `install-update-version` | invoke, `{ version, agreed }` | `{ status: 'ok', version }` once the picked version is downloaded, or `{ status: 'error', message }`; only a version of the last list read, with the user's agreement (`web-app/electron/shell-helpers.js#installUpdateVersion`); added 2026-11-16 | `installUpdateVersion` | `AppUpdateService.installVersion` (`web-app/src/app/features/settings/app-update.service.ts#installVersion`) |
| `get-data-file` | invoke | the path of `data/workspace.json` under the user data folder; takes no argument (`web-app/electron/shell-helpers.js#dataFilePath`) | `getDataFile` | `SettingsComponent` |
| `show-data-file` | invoke | shows that file in the file manager of the system; takes no argument, so the renderer cannot name another path; `{status:'ok'}`, or `{status:'error',message}` when nothing is saved yet or the file manager refuses, never a throw (`web-app/electron/shell-helpers.js#showDataFile`) | `showDataFile` | `SettingsComponent` |
| `save-export-file` | invoke, `{ name, content }` | `{ status: 'saved', file }` with the base name, `{ status: 'cancelled' }`, or `{ status: 'error', message }` with a fixed sentence and the error code; only the last segment of `name` is offered to the system's save dialog, the text is capped at 20 MB (`web-app/electron/shell-helpers.js#saveExportFile`; `web-app/electron/preload.test.js#saveExportFile sends a file name and the text on the save-export-file channel, and no path`); added 2026-11-19 | `saveExportFile` | `ConnectionsComponent` (`web-app/src/app/features/connections/connections.component.ts#runFullExport`) |
| `get-shell-logs` | invoke, a number | the shell's lines after that id; not a finite number reads all |
| `clear-shell-logs` | invoke | none; forgets them ([[pages/services/web-app/features-logs]]) |
| `open-dev-tools` | invoke | none; opens the developer tools of the main window only when the sender is the main window's own webContents, and does nothing when the window is gone or destroyed or another sender asks; takes no argument, so the renderer cannot choose a target (`web-app/electron/shell-helpers.js#openDevTools`) | `openDevTools` | `SettingsComponent` (`web-app/src/app/features/settings/settings.component.ts#openDevTools`) |
| `set-active-runs` | `ipcMain.on`, a number | none; how many automatic resubmits run, kept only as a whole number from 0 to 1000 from the main window's own webContents, else the last one stays (`web-app/electron/shell-helpers.js#acceptActiveRuns`); quitting asks first while it is above 0 | `setActiveRuns` | `App` (`web-app/src/app/app.ts#activeRunCount`) |
| `update-status` | main to renderer | `{status, version?, percent?, message?, releaseNotes?}` (`web-app/electron/main.js#function sendUpdateStatus(status, data = {}) {`) | `onUpdateStatus` | `AppUpdateService.initialize` (`web-app/src/app/features/settings/app-update.service.ts#shell`) |
| `navigate` | main to renderer | route string, from the tray (`web-app/electron/main.js#mainWindow.webContents.send('navigate', '/entities');`, `web-app/electron/main.js#mainWindow.webContents.send('navigate', '/connections');`), and from Ctrl+N, or Cmd+N on macOS, which sends `/connections` (`web-app/electron/shell-helpers.js#shellShortcut`) | `onNavigate` | `app.ts` |
| `change-connection` | main to renderer | connection id from tray (`web-app/electron/main.js#buildConnectionMenuItem`) | `onChangeConnection` | `app.ts`, which makes an open connection the active one and connects a closed one |
| `connections-updated` | `ipcMain.on`, nothing | none; since 2026-11-26 the page sends it when its open connections change (`connectionsChanged`), and the handler takes no argument: the tray is built again from the API's own `connections/open`, each open connection a checked item (`web-app/electron/shell-helpers.js#openConnectionIds`, `web-app/electron/shell-helpers.js#trayConnectionItem`); a read that fails checks none | `connectionsChanged` | `web-app/src/app/app.ts#App` |

Removed on 2026-11-13 with the native menu: `toggle-dev-mode`, `clear-all-data` and `menu-new-connection`, with their preload members and listeners. The read-only getter `get-self-update-blocker` (above) has its answer is decided in the main process from `process.platform` and two variables the packages set, `PORTABLE_EXECUTABLE_FILE` (the portable launcher of electron-builder, the `app-builder-lib` package (`templates/nsis/portable.nsi`)) and `APPIMAGE`; it sends nothing to the main process and changes nothing. With a reason, the renderer offers neither Download nor Restart to Update, only the download page ([[pages/services/web-app]]).

`open-dev-tools` (2026-11-14, every build): the developer tools show each request to the local API with its `X-Api-Key`, and nothing the page cannot already read through `getApiSecret`. Its no-argument contract is pinned in `web-app/electron/preload.test.js`, its guards in `web-app/electron/shell-helpers.test.js`.

The preload bridge also exposes `platform`, `isElectron` (`web-app/electron/preload.js#getSelfUpdateBlocker:`). Since 2026-11-13 `window.electronAPI` is the only global it exposes: the generic `window.electron.on`, whose one caller in `web-app/src` went with the clear-all-data listener, was removed. `web-app/electron/preload.test.js#originalLog` loads the preload against a fake `electron` module and asserts that one global and the channels its listeners subscribe to, `change-connection`, `navigate` and `update-status` (`web-app/electron/preload.test.js#the preload exposes only window.electronAPI, with no generic channel listener`). The preload has two `ipcRenderer.send`: `setActiveRuns`, on its fixed channel and with a number only (`web-app/electron/preload.test.js#setActiveRuns sends only a number on the set-active-runs channel, never a name or a body`), and, since 2026-11-26, `connectionsChanged`, on its fixed channel and with nothing (`web-app/electron/preload.test.js#connectionsChanged sends the connections-updated channel alone, never an id or a name`). Any script running in the window can call `getApiSecret`; the secret is therefore only as protected as the page content, see [[pages/invariants/local-authenticated-api]].

## Tray

The tray calls the API itself with Node `http` and the secret header (`web-app/electron/main.js`), for `connections`, `connectiongroups` and, since 2026-11-26, `connections/open`, 5 s timeout, returning `[]` on any error (`web-app/electron/main.js#req.on('error', (error) => {`). It is first built at tray creation, before the API is likely to be up, and refreshed when the API becomes healthy, when the page says its open connections changed (`connections-updated`) and by a connection click (`web-app/electron/main.js#buildConnectionMenuItem`). Menu labels use `connection.name`, or "Unnamed connection" (`web-app/electron/shell-helpers.js#trayConnectionItem`).

## Quitting while a resubmit runs

Since 2026-11-20 `before-quit` first asks `web-app/electron/shell-helpers.js#quitDecision`: with the last count of `set-active-runs` above 0 it shows a native box, "A resubmit is still running." (plural for more), with Keep running, the default and Escape, and Quit and stop. Keep running cancels the quit, shows the window and leaves the API running. An update's quit is let through: electron-updater's `quitAndInstall` emits `before-quit-for-update` on Electron's own `autoUpdater` before `app.quit()`. Closing the window still hides it.
