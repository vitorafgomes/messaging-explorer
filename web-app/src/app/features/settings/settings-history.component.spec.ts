import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { MatDialog } from '@angular/material/dialog';
import { OverlayContainer } from '@angular/cdk/overlay';
import { Observable, of, throwError } from 'rxjs';
import { ApiService } from '../../core/services';
import { HistoryState } from './history.service';
import { SettingsHistoryComponent } from './settings-history.component';

const words = (node: Element | null | undefined) => (node?.textContent ?? '').replace(/\s+/g, ' ').trim();
const off = (over: Partial<HistoryState> = {}): HistoryState => ({ enabled: false, keepDays: 7, file: '/home/someone/data/history.db', sizeBytes: 0, oldestRecord: null, operations: 0, countReadings: 0, ...over });
const on = (over: Partial<HistoryState> = {}): HistoryState => off({ enabled: true, ...over });
const fail = (status: number, message?: string) => throwError(() => new HttpErrorResponse({ status, error: message ? { message } : null }));

const NOTE = 'Off unless you turn it on. With it off, the totals and charts of Monitoring cover only the current session and nothing more is written to disk.';
const STORED = 'Stored: the name of the connection and of each queue, topic and subscription; counts with their time; each operation this app ran, with how many and what was left behind.';
const NEVER = 'Never stored: the body or the properties of a message, a connection string, a password or a key.';

describe('SettingsHistoryComponent: the row "Monitoring history" of Settings, Data', () => {
  let api: { get: ReturnType<typeof vi.fn>; put: ReturnType<typeof vi.fn>; delete: ReturnType<typeof vi.fn> };

  async function render(start: HistoryState | Observable<unknown> = off()) {
    api = {
      get: vi.fn((): Observable<unknown> => start instanceof Observable ? start : of(start)),
      put: vi.fn((_: string, body: { enabled: boolean; keepDays: number }): Observable<unknown> => of(off({ ...(start instanceof Observable ? {} : start), ...body }))),
      delete: vi.fn((): Observable<unknown> => of(undefined)),
    };
    await TestBed.configureTestingModule({
      imports: [SettingsHistoryComponent],
      providers: [provideNoopAnimations(), { provide: ApiService, useValue: api }],
    }).compileComponents();
    const fixture = TestBed.createComponent(SettingsHistoryComponent);
    const el = fixture.nativeElement as HTMLElement;
    const refresh = async () => { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); };
    await refresh();
    const overlay = () => TestBed.inject(OverlayContainer).getContainerElement();
    return {
      fixture, el, refresh, overlay,
      checkbox: () => el.querySelector<HTMLInputElement>('mat-checkbox input')!,
      block: () => el.querySelector('[data-testid="history-block"]'),
      toggles: () => Array.from(el.querySelectorAll<HTMLButtonElement>('mat-button-toggle button')),
      deleteButton: () => Array.from(el.querySelectorAll('button')).find(b => words(b) === 'Delete history now')!,
      dialogButton: (text: string) => Array.from(overlay().querySelectorAll('button')).find(b => words(b) === text)!,
      alert: () => words(el.querySelector('[role="alert"]')),
    };
  }

  afterEach(() => {
    TestBed.inject(MatDialog).closeAll();
    TestBed.inject(OverlayContainer).ngOnDestroy();
    vi.clearAllMocks();
  });

  it('is off at first: the row says "Monitoring history", an unchecked "Keep a history on this computer" and the note, and nothing of the block below', async () => {
    const { el, checkbox, block } = await render();

    expect(words(el.querySelector('.row-label'))).toBe('Monitoring history');
    expect(words(el.querySelector('mat-checkbox'))).toBe('Keep a history on this computer');
    expect(checkbox().checked, 'off until the user turns it on').toBe(false);
    expect(words(el.querySelector('.row-body .muted'))).toBe(NOTE);
    expect(block(), 'with it off the period, the file and Delete history now are not drawn').toBeNull();
    expect(words(el)).not.toContain('Design, not built');
    expect(api.get.mock.calls).toStrictEqual([['history']]);
    expect(api.put).not.toHaveBeenCalled();
  });

  it('ticking the box stores the setting on with its period and draws the block: the four periods, the file and what is and is never stored', async () => {
    const { checkbox, block, toggles, refresh, deleteButton } = await render();

    checkbox().click();
    await refresh();

    expect(api.put.mock.calls).toStrictEqual([['history/settings', { enabled: true, keepDays: 7 }]]);
    expect(checkbox().checked).toBe(true);
    const rows = Array.from(block()!.querySelectorAll('.setting-row'));
    expect(words(rows[0].querySelector('.row-label'))).toBe('Keep it for');
    expect(toggles().map(words)).toStrictEqual(['1 day', '7 days', '30 days', '90 days']);
    expect(toggles().map(t => t.getAttribute('aria-checked')), 'the period stored is the one pressed').toStrictEqual(['false', 'true', 'false', 'false']);
    expect(words(rows[0].querySelector('.muted'))).toBe('Anything older is deleted when the app starts and once an hour while it runs.');
    expect(words(rows[1].querySelector('.row-label'))).toBe('History file');
    expect(words(rows[1].querySelector('.mono')), 'the path the API answered').toBe('/home/someone/data/history.db');
    expect(words(rows[1].querySelector('[data-testid="history-holds"]')), 'a history with no record says so').toBe('No record yet.');
    expect(words(rows[1])).toContain(STORED);
    expect(words(rows[1])).toContain(NEVER);
    expect(deleteButton(), 'Delete history now sits in the row of the file').not.toBeUndefined();
  });

  it('says what the file holds: its size, its oldest record and how many operations and count readings', async () => {
    const { el } = await render(on({ sizeBytes: 3_355_443, oldestRecord: '2026-11-09T10:00:00Z', operations: 1214, countReadings: 2016 }));
    expect(words(el.querySelector('[data-testid="history-holds"]'))).toBe('3.2 MB, oldest record Nov 9, 2026, 1,214 operations and 2,016 count readings.');
  });

  it('says one operation and one count reading in the singular, and a small file in KB', async () => {
    const { el } = await render(on({ sizeBytes: 12_288, oldestRecord: '2026-11-09T10:00:00Z', operations: 1, countReadings: 1 }));
    expect(words(el.querySelector('[data-testid="history-holds"]'))).toBe('12 KB, oldest record Nov 9, 2026, 1 operation and 1 count reading.');
  });

  it('choosing another period stores it, and choosing the one already stored sends nothing', async () => {
    const { toggles, refresh } = await render(on());

    toggles()[1].click();
    await refresh();
    expect(api.put).not.toHaveBeenCalled();

    toggles()[3].click();
    await refresh();
    expect(api.put.mock.calls).toStrictEqual([['history/settings', { enabled: true, keepDays: 90 }]]);
    expect(toggles().map(t => t.getAttribute('aria-checked'))).toStrictEqual(['false', 'false', 'false', 'true']);
  });

  it('turning it off with no record stores the setting off at once and hides the block', async () => {
    const { checkbox, block, refresh, overlay } = await render(on());

    checkbox().click();
    await refresh();

    expect(overlay().querySelector('mat-dialog-container'), 'nothing to delete, nothing to ask').toBeNull();
    expect(api.put.mock.calls).toStrictEqual([['history/settings', { enabled: false, keepDays: 7 }]]);
    expect(block()).toBeNull();
  });

  it('turning it off while it holds records asks first, says how many are deleted, and sends nothing on Cancel', async () => {
    const { checkbox, refresh, overlay, dialogButton } = await render(on({ operations: 1214, countReadings: 2016, sizeBytes: 9000, oldestRecord: '2026-11-09T10:00:00Z' }));

    checkbox().click();
    await refresh();
    expect(words(overlay().querySelector('mat-dialog-container'))).toContain('Turn the Monitoring history off?');
    expect(words(overlay().querySelector('mat-dialog-container'))).toContain('The history on this computer is deleted: 3,230 records. No broker is touched. It cannot be undone.');
    dialogButton('Cancel').click();
    await refresh();
    expect(api.put).not.toHaveBeenCalled();
    expect(checkbox().checked, 'the box stays ticked').toBe(true);

    checkbox().click();
    await refresh();
    dialogButton('Turn off and delete').click();
    await refresh();
    expect(api.put.mock.calls).toStrictEqual([['history/settings', { enabled: false, keepDays: 7 }]]);
  });

  it('Delete history now asks first; Cancel deletes nothing; confirming deletes and reads the state again, with the setting still on', async () => {
    const { deleteButton, refresh, overlay, dialogButton, checkbox, el } = await render(on({ operations: 3, countReadings: 0, sizeBytes: 9000, oldestRecord: '2026-11-09T10:00:00Z' }));

    deleteButton().click();
    await refresh();
    expect(words(overlay().querySelector('mat-dialog-container'))).toContain('Every record of the history on this computer is deleted. The setting stays on. No broker is touched. It cannot be undone.');
    dialogButton('Cancel').click();
    await refresh();
    expect(api.delete).not.toHaveBeenCalled();

    api.get.mockReturnValue(of(on()));
    deleteButton().click();
    await refresh();
    dialogButton('Delete history').click();
    await refresh();
    expect(api.delete.mock.calls).toStrictEqual([['history']]);
    expect(api.get).toHaveBeenCalledTimes(2);
    expect(checkbox().checked).toBe(true);
    expect(words(el.querySelector('[data-testid="history-holds"]'))).toBe('No record yet.');
  });

  it('a setting that cannot be read says so with the API\'s sentence and Retry, and draws no box', async () => {
    const { alert, el, refresh } = await render(fail(500, 'Could not read the Monitoring history.'));

    expect(alert()).toBe('The Monitoring history setting could not be read. Could not read the Monitoring history. Retry');
    expect(el.querySelector('mat-checkbox')).toBeNull();

    api.get.mockReturnValue(of(off()));
    Array.from(el.querySelectorAll('button')).find(b => words(b) === 'Retry')!.click();
    await refresh();
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(el.querySelector('mat-checkbox')).not.toBeNull();
  });

  it('a change that fails says "The setting was not changed." with the API\'s sentence and leaves the box as it was', async () => {
    const { checkbox, refresh, alert, block } = await render();
    api.put.mockReturnValue(fail(500, 'Could not save the Monitoring history setting.'));

    checkbox().click();
    await refresh();

    expect(alert()).toBe('The setting was not changed. Could not save the Monitoring history setting.');
    expect(checkbox().checked).toBe(false);
    expect(block()).toBeNull();
  });

  it('a period that fails to save says "The period was not changed." and a delete that fails says "The history was not deleted."', async () => {
    const { toggles, deleteButton, dialogButton, refresh, alert } = await render(on());
    api.put.mockReturnValue(fail(0));
    toggles()[0].click();
    await refresh();
    expect(alert()).toBe('The period was not changed. The local API of this app did not answer.');
    expect(toggles().map(t => t.getAttribute('aria-checked'))).toStrictEqual(['false', 'true', 'false', 'false']);

    api.delete.mockReturnValue(fail(500, 'Could not delete the Monitoring history.'));
    deleteButton().click();
    await refresh();
    dialogButton('Delete history').click();
    await refresh();
    expect(alert()).toBe('The history was not deleted. Could not delete the Monitoring history.');
  });

  it('an API that answers 404 for the route draws nothing', async () => {
    const { el } = await render(fail(404));
    expect(words(el)).toBe('');
  });
});
