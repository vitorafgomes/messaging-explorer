import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { Component } from '@angular/core';
import { Router, provideRouter } from '@angular/router';
import { MatDialog } from '@angular/material/dialog';
import { OverlayContainer } from '@angular/cdk/overlay';
import { Observable, Subject, of, throwError } from 'rxjs';
import { ApiService } from '../../core/services';
import { SettingsLocalBrokersComponent } from './settings-local-brokers.component';
import { LocalBroker, LocalBrokersState } from './local-brokers.service';

/** The text of an element as a reader hears it: every text node outside an `aria-hidden` icon, separated by one space. */
function words(node: Element | null | undefined): string {
  if (!node) return '';
  const walker = document.createTreeWalker(node, NodeFilter.SHOW_TEXT);
  const parts: string[] = [];
  while (walker.nextNode()) if (!walker.currentNode.parentElement?.closest('[aria-hidden="true"]')) parts.push(walker.currentNode.textContent ?? '');
  return parts.join(' ').replace(/\s+/g, ' ').trim();
}

const SB_WHAT = 'The emulator Microsoft publishes, with the database it needs. It is an emulator: it reports no message counts and does not fail the way the real service does.';
const RABBIT_WHAT = 'A real RabbitMQ with its management screen. The app writes a password of its own for it and never uses the guest account.';
const FOOTER = 'Add downloads the images and creates the containers, stopped, and adds the connection: about 2 GB for the Service Bus emulator, about 200 MB for RabbitMQ. A broker runs only after Start, one without the other, and nothing starts with the app. Both listen on this computer only. A broker stops when you press Stop or quit the app. Remove deletes its containers and its data; the connection and the downloaded images stay.';
const PORT_IN_USE = 'Port 5682 is in use by another program on this computer. Stop that program, or the RabbitMQ it belongs to, and try again.';
const LICENSE_URL = 'https://github.com/Azure/azure-service-bus-emulator-installer/blob/main/EMULATOR_EULA.txt';

const servicebus = (over: Partial<LocalBroker> = {}): LocalBroker => ({
  id: 'servicebus', name: 'Local Service Bus', state: 'notAdded', added: false, failure: null, failurePort: null, message: null, since: null,
  connectionId: 'local-servicebus', needsLicense: true, licenseAccepted: false, ...over,
});
const rabbitmq = (over: Partial<LocalBroker> = {}): LocalBroker => ({
  id: 'rabbitmq', name: 'Local RabbitMQ', state: 'notAdded', added: false, failure: null, failurePort: null, message: null, since: null,
  connectionId: 'local-rabbitmq', needsLicense: false, licenseAccepted: false, ...over,
});

const fail = (status: number, message?: string) => throwError(() => new HttpErrorResponse({ status, error: message ? { message } : null }));

@Component({ template: '' })
class ConnectionsStub {}

describe('SettingsLocalBrokersComponent: the group "Local test brokers" of Settings', () => {
  let state: LocalBrokersState;
  let api: { get: ReturnType<typeof vi.fn>; post: ReturnType<typeof vi.fn>; delete: ReturnType<typeof vi.fn> };

  async function render(start: LocalBrokersState = { docker: 'notAsked', brokers: [servicebus(), rabbitmq()] }, open = true) {
    state = start;
    api = {
      get: vi.fn((): Observable<unknown> => of(state)),
      post: vi.fn((): Observable<unknown> => of(undefined)),
      delete: vi.fn((): Observable<unknown> => of(undefined)),
    };
    await TestBed.configureTestingModule({
      imports: [SettingsLocalBrokersComponent],
      providers: [provideNoopAnimations(), provideRouter([{ path: 'connections', component: ConnectionsStub }]), { provide: ApiService, useValue: api }],
    }).compileComponents();
    const fixture = TestBed.createComponent(SettingsLocalBrokersComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const refresh = async () => { fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); };
    const name = () => el.querySelector<HTMLButtonElement>('section[aria-label="Local test brokers"] h2 > button');
    if (open) { name()!.click(); await refresh(); }
    const row = (label: string) => Array.from(el.querySelectorAll('.setting-row')).find(r => words(r.querySelector('.row-label')) === label) as HTMLElement | undefined;
    const status = (label: string) => words(row(label)?.querySelector('.status'));
    const buttons = (label: string) => Array.from(row(label)?.querySelectorAll<HTMLElement>('.actions button, .actions a') ?? []);
    const button = (label: string, text: string) => buttons(label).find(b => words(b) === text || b.getAttribute('aria-label') === text);
    const gets = () => api.get.mock.calls.filter(c => c[0] === 'local-brokers').length;
    return { fixture, el, refresh, name, row, status, buttons, button, gets, group: () => el.querySelector('section[aria-label="Local test brokers"]') };
  }

  afterEach(() => {
    TestBed.inject(MatDialog).closeAll();
    TestBed.inject(OverlayContainer).ngOnDestroy();
    vi.useRealTimers();
    vi.clearAllMocks();
    delete (window as any).electronAPI;
  });

  it('the group starts closed and asks nothing of the API until it is opened', async () => {
    const { el, name, refresh, gets, group } = await render(undefined, false);
    expect(name(), 'the name of the group is a button').not.toBeNull();
    expect(words(name()), 'the button is named by the group name alone').toBe('Local test brokers');
    expect(name()!.getAttribute('aria-expanded'), 'the group starts closed').toBe('false');
    expect(name()!.querySelector('svg')!.style.transform, 'the chevron is turned to the side while closed').toBe('rotate(-90deg)');
    expect(words(group()!.querySelector('.group-head')), 'the name and the description show while closed')
      .toBe('Local test brokers A broker to try the app with, added to Docker when you ask. Nothing is installed on this computer.');
    expect(words(group()), 'the "Design, not built" mark of the artboard is not built').not.toContain('Design, not built');
    expect(group()!.querySelector('.group-body'), 'none of the content is rendered while closed').toBeNull();
    expect(api.get, 'nothing is asked of the API while the group is closed').not.toHaveBeenCalled();

    name()!.click();
    await refresh();
    await refresh();
    expect(name()!.getAttribute('aria-expanded'), 'a click on the name opens the group').toBe('true');
    expect(name()!.querySelector('svg')!.style.transform, 'the chevron points down while open').toBe('');
    expect(api.get.mock.calls, 'opening reads GET api/local-brokers once').toStrictEqual([['local-brokers']]);
    expect(el.querySelectorAll('.setting-row').length, 'the two brokers are drawn').toBe(2);
    expect(gets(), 'and nothing more is read while no broker is adding or starting').toBe(1);
  });

  it('a broker not added offers Add, and the Service Bus only after its license is accepted', async () => {
    const { el, row, status, buttons, button, refresh, gets } = await render();
    expect(Array.from(el.querySelectorAll('.setting-row .row-label')).map(words), 'Azure Service Bus, then RabbitMQ').toStrictEqual(['Azure Service Bus', 'RabbitMQ']);
    expect(status('Azure Service Bus'), 'the emulator asks for its license first').toBe('Not added. Accept the license below to add it.');
    expect(words(row('Azure Service Bus')!.querySelector('.what')), 'what the emulator is, word for word').toBe(SB_WHAT);
    expect(words(row('RabbitMQ')!.querySelector('.what')), 'what RabbitMQ is, word for word').toBe(RABBIT_WHAT);
    expect(words(row('Azure Service Bus')!.querySelector('mat-checkbox')), 'the license checkbox')
      .toBe('I accept the license of the Azure Service Bus emulator and of the database it runs on');
    expect(words(row('Azure Service Bus')!.querySelector('.license')), 'the license is the user\'s to accept')
      .toBe('The license is Microsoft\'s and it is yours to accept: this app never accepts it for you. Read the license');
    expect(row('RabbitMQ')!.querySelector('mat-checkbox'), 'RabbitMQ has no license to accept').toBeNull();

    const addSb = button('Azure Service Bus', 'Add a local Azure Service Bus to Docker') as HTMLButtonElement;
    expect(buttons('Azure Service Bus').map(words), 'one button, Add').toStrictEqual(['Add']);
    expect(addSb.disabled, 'Add of the emulator is disabled until the box is ticked').toBe(true);
    expect(status('RabbitMQ'), 'RabbitMQ is simply not added').toBe('Not added.');
    expect(buttons('RabbitMQ').map(b => [words(b), b.getAttribute('aria-label'), (b as HTMLButtonElement).disabled]), 'RabbitMQ offers Add, enabled')
      .toStrictEqual([['Add', 'Add a local RabbitMQ to Docker', false]]);

    button('RabbitMQ', 'Add')!.click();
    await refresh();
    expect(api.post.mock.calls, 'Add of RabbitMQ sends no body').toStrictEqual([['local-brokers/rabbitmq', null]]);
    expect(gets(), 'the state is read again after the add').toBe(2);

    row('Azure Service Bus')!.querySelector<HTMLInputElement>('mat-checkbox input')!.click();
    await refresh();
    expect(status('Azure Service Bus'), 'once ticked, the emulator is simply not added').toBe('Not added.');
    expect((button('Azure Service Bus', 'Add') as HTMLButtonElement).disabled, 'Add is enabled once the box is ticked').toBe(false);
    button('Azure Service Bus', 'Add')!.click();
    await refresh();
    expect(api.post.mock.calls[1], 'Add of the emulator sends the acceptance').toStrictEqual(['local-brokers/servicebus', { licenseAccepted: true }]);
  });

  it('each state shows its words and its buttons', async () => {
    const since = new Date(2026, 10, 24, 10, 41).toISOString();
    const { fixture, status, buttons, button, refresh } = await render({ docker: 'available', brokers: [servicebus({ state: 'adding', licenseAccepted: true }), rabbitmq({ state: 'stopped' })] });
    expect(status('Azure Service Bus'), 'adding').toBe('Adding: downloading the images and creating the containers. This can take a few minutes.');
    expect(buttons('Azure Service Bus'), 'no button while adding').toStrictEqual([]);
    expect(status('RabbitMQ'), 'stopped').toBe('Added, stopped. The connection "Local RabbitMQ" is in Connections.');
    expect(buttons('RabbitMQ').map(b => [words(b), b.getAttribute('aria-label')]), 'Start, then Remove').toStrictEqual([
      ['Start', 'Start the local RabbitMQ'], ['Remove', 'Remove the local RabbitMQ and its data']]);
    expect(button('RabbitMQ', 'Remove')!.closest('.apart'), 'Remove sits apart from the routine action').not.toBeNull();
    expect(button('RabbitMQ', 'Start')!.closest('.apart'), 'Start is not in the destructive place').toBeNull();

    button('RabbitMQ', 'Start')!.click();
    await refresh();
    expect(api.post.mock.calls, 'Start sends POST start').toStrictEqual([['local-brokers/rabbitmq/start', null]]);

    state = { docker: 'available', brokers: [servicebus({ state: 'running', since, licenseAccepted: true }), rabbitmq({ state: 'starting' })] };
    fixture.componentInstance.load();
    await refresh();
    expect(status('Azure Service Bus'), 'running, with the time it started').toBe('Running since 10:41. The connection "Local Service Bus" is in Connections.');
    expect(buttons('Azure Service Bus').map(b => [words(b), b.getAttribute('aria-label')]), 'Stop, then Open in Connections').toStrictEqual([
      ['Stop', 'Stop the local Azure Service Bus'], ['Open in Connections', null]]);
    expect(status('RabbitMQ'), 'starting').toBe('Starting: waiting for the broker to answer.');
    expect(buttons('RabbitMQ'), 'no button while starting').toStrictEqual([]);

    button('Azure Service Bus', 'Stop')!.click();
    await refresh();
    expect(api.post.mock.calls[1], 'Stop sends POST stop').toStrictEqual(['local-brokers/servicebus/stop', null]);

    state = { docker: 'available', brokers: [servicebus({ state: 'running', since: null, licenseAccepted: true }), rabbitmq()] };
    fixture.componentInstance.load();
    await refresh();
    expect(status('Azure Service Bus'), 'running, after the API restarted and does not know since when')
      .toBe('Running. The connection "Local Service Bus" is in Connections.');
  });

  it('a failure shows the sentence of the API and Try again', async () => {
    const { fixture, row, status, buttons, button, refresh } = await render({ docker: 'available', brokers: [
      servicebus({ state: 'failed', failure: 'downloadFailed', message: 'The images could not be downloaded. Check the connection to the internet and try again.', licenseAccepted: true }),
      rabbitmq({ state: 'failed', added: true, failure: 'portInUse', failurePort: 5682, message: PORT_IN_USE }),
    ] });
    expect(status('RabbitMQ'), 'a broker added that did not start is added and stopped').toBe('Added, stopped.');
    expect(words(row('RabbitMQ')!.querySelector('.error-panel[role="alert"]')), 'the error panel says it did not start, then the sentence of the API')
      .toBe(`It did not start. ${PORT_IN_USE}`);
    expect(buttons('RabbitMQ').map(b => [words(b), b.getAttribute('aria-label')]), 'Try again, then Remove').toStrictEqual([
      ['Try again', 'Start the local RabbitMQ'], ['Remove', 'Remove the local RabbitMQ and its data']]);
    expect(status('Azure Service Bus'), 'a download that failed is an add that failed: nothing was added').toBe('Not added.');
    expect(buttons('Azure Service Bus').map(words), 'Try again only: there is nothing to remove').toStrictEqual(['Try again']);

    button('RabbitMQ', 'Try again')!.click();
    await refresh();
    button('Azure Service Bus', 'Try again')!.click();
    await refresh();
    expect(api.post.mock.calls, 'Try again does what failed: start RabbitMQ again, add the emulator again').toStrictEqual([
      ['local-brokers/rabbitmq/start', null], ['local-brokers/servicebus', { licenseAccepted: true }]]);

    state = { docker: 'notFound', brokers: [servicebus({ state: 'failed', failure: 'downloadFailed', message: 'x', licenseAccepted: true }), rabbitmq()] };
    fixture.componentInstance.load();
    await refresh();
    button('RabbitMQ', 'Add')!.click();
    state = { docker: 'notFound', brokers: [servicebus(), rabbitmq({ state: 'failed', failure: 'dockerNotFound', message: 'Docker was not found on this computer.' })] };
    fixture.componentInstance.load();
    await refresh();
    expect(status('RabbitMQ'), 'an add this screen sent that failed leaves the broker not added').toBe('Not added.');
    expect(buttons('RabbitMQ').map(words), 'and Try again adds it again, with no Remove').toStrictEqual(['Try again']);
    button('RabbitMQ', 'Try again')!.click();
    await refresh();
    expect(api.post.mock.calls.at(-1), 'Try again sends the add again').toStrictEqual(['local-brokers/rabbitmq', null]);

    state = { docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'stopped' })] };
    fixture.componentInstance.load();
    await refresh();
    state = { docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'failed', added: true, failure: 'other', message: 'The broker did not start.' })] };
    fixture.componentInstance.load();
    await refresh();
    expect(status('RabbitMQ'), 'a failure of a broker the API says is added is a broker added that did not start').toBe('Added, stopped.');
    expect(buttons('RabbitMQ').map(words), 'Try again starts it, and Remove is offered').toStrictEqual(['Try again', 'Remove']);
  });

  it('whether a failed broker was added is what the API says, not what this screen sent', async () => {
    const { status, buttons, button, refresh } = await render({ docker: 'available', brokers: [
      servicebus({ state: 'failed', added: true, failure: 'downloadFailed', message: 'x', licenseAccepted: true }),
      rabbitmq({ state: 'failed', added: false, failure: 'other', message: 'Docker could not complete the operation on the local broker.' }),
    ] });

    expect(status('RabbitMQ'), 'a failure the API reports for a broker it did not add, read after a restart of the app').toBe('Not added.');
    expect(buttons('RabbitMQ').map(words), 'nothing to remove: Try again only').toStrictEqual(['Try again']);
    expect(status('Azure Service Bus'), 'a broker the API says is added stays added, whatever failed').toBe('Added, stopped.');
    expect(buttons('Azure Service Bus').map(words)).toStrictEqual(['Try again', 'Remove']);

    button('RabbitMQ', 'Try again')!.click();
    await refresh();
    expect(api.post.mock.calls.at(-1), 'Try again adds what was not added').toStrictEqual(['local-brokers/rabbitmq', null]);
  });

  it('Docker is named only after it was asked, and without it the group says how to install it', async () => {
    const { fixture, row, refresh } = await render();
    expect(row('Docker'), 'no Docker row before the API asked Docker anything').toBeUndefined();

    state = { docker: 'available', brokers: [servicebus(), rabbitmq()] };
    fixture.componentInstance.load();
    await refresh();
    expect(words(row('Docker')!.querySelector('.row-body')), 'Docker answered').toBe('Docker is running on this computer.');

    for (const docker of ['notFound', 'notRunning', 'composeMissing'] as const) {
      state = { docker, brokers: [servicebus(), rabbitmq()] };
      fixture.componentInstance.load();
      await refresh();
      const body = row('Docker')!.querySelector('.row-body')!;
      expect(words(body.querySelector('.docker-line')), `${docker}: the line`).toBe('Docker was not found on this computer, or it is not running.');
      expect(words(body.querySelector('.warning')), `${docker}: the warning panel`)
        .toBe('These brokers run only in Docker. Install Docker and start it, then press Add again: this app installs nothing itself and runs no broker outside a container.');
      const link = body.querySelector<HTMLAnchorElement>('a.install-docker');
      expect(words(link), `${docker}: a link that looks like a button`).toBe('Install Docker');
      expect(words(link?.nextElementSibling), `${docker}: what the link opens`).toBe('Opens Docker\'s own install page for this system in your browser.');
    }
  });

  it('the footer and the two links', async () => {
    const pages: [string | undefined, string][] = [
      ['win32', 'https://docs.docker.com/desktop/setup/install/windows-install/'],
      ['darwin', 'https://docs.docker.com/desktop/setup/install/mac-install/'],
      ['linux', 'https://docs.docker.com/desktop/setup/install/linux/'],
      [undefined, 'https://docs.docker.com/get-started/get-docker/'],
    ];
    for (const [platform, page] of pages) {
      TestBed.resetTestingModule();
      if (platform) (window as any).electronAPI = { platform }; else delete (window as any).electronAPI;
      const { el, row, group } = await render({ docker: 'notRunning', brokers: [servicebus(), rabbitmq()] });
      const install = row('Docker')!.querySelector<HTMLAnchorElement>('a.install-docker')!;
      expect([install.getAttribute('href'), install.target, install.rel], `Install Docker on ${platform ?? 'a browser'} opens Docker's page for that system`)
        .toStrictEqual([page, '_blank', 'noopener noreferrer']);
      const license = Array.from(el.querySelectorAll<HTMLAnchorElement>('a')).find(a => words(a) === 'Read the license')!;
      expect([license.getAttribute('href'), license.target, license.rel], 'Read the license opens the emulator license')
        .toStrictEqual([LICENSE_URL, '_blank', 'noopener noreferrer']);
      expect(words(group()!.querySelector('.footer')), 'the footer, word for word').toBe(FOOTER);
      expect(words(group()), 'no text names the ports of a RabbitMQ or a Service Bus of the user').not.toMatch(/567[23]/);
    }
  });

  it('Remove deletes only after the confirmation', async () => {
    const { button, refresh, gets } = await render({ docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'stopped' })] });
    const confirm = () => document.querySelector('app-confirm-dialog');
    const confirmButton = (label: string) => Array.from(confirm()?.querySelectorAll<HTMLButtonElement>('button') ?? []).find(b => words(b) === label)!;
    const settle = async () => { await refresh(); await new Promise(r => setTimeout(r, 50)); await refresh(); };

    button('RabbitMQ', 'Remove')!.click();
    await settle();
    expect(words(confirm()?.querySelector('h2')), 'the confirmation names the broker').toContain('Remove the local RabbitMQ?');
    expect(words(confirm()?.querySelector('mat-dialog-content p')), 'it says what is deleted and what stays')
      .toBe('Its containers and its data are deleted. The connection "Local RabbitMQ" and the downloaded images stay.');
    expect(api.delete, 'nothing is deleted before the confirmation').not.toHaveBeenCalled();

    confirmButton('Cancel').click();
    await settle();
    expect(api.delete, 'Cancel deletes nothing').not.toHaveBeenCalled();

    button('RabbitMQ', 'Remove')!.click();
    await settle();
    confirmButton('Remove').click();
    await settle();
    expect(api.delete.mock.calls, 'Remove confirmed sends DELETE').toStrictEqual([['local-brokers/rabbitmq']]);
    expect(gets(), 'and the state is read again').toBe(2);
  });

  it('Open in Connections goes to the Connections screen', async () => {
    const { button, fixture } = await render({ docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'running', since: new Date().toISOString() })] });
    const open = button('RabbitMQ', 'Open in Connections')!;
    expect(open.getAttribute('href'), 'a link to the Connections screen').toBe('/connections');
    open.click();
    await fixture.whenStable();
    expect(TestBed.inject(Router).url, 'the click goes to Connections').toBe('/connections');
  });

  it('a second click while an operation is being sent sends nothing, and the buttons of that row wait for the answer', async () => {
    const { button, refresh } = await render({ docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'stopped', added: true })] });
    const answer = new Subject<void>();
    api.post.mockReturnValue(answer);

    button('RabbitMQ', 'Start')!.click();
    await refresh();
    expect((button('RabbitMQ', 'Start') as HTMLButtonElement).disabled, 'Start waits for the answer of the API').toBe(true);
    expect((button('RabbitMQ', 'Remove') as HTMLButtonElement).disabled, 'and so does Remove of the same broker').toBe(true);
    button('RabbitMQ', 'Start')!.click();
    await refresh();
    expect(api.post, 'one start was sent, not two').toHaveBeenCalledTimes(1);

    answer.next();
    answer.complete();
    await refresh();
    expect((button('RabbitMQ', 'Start') as HTMLButtonElement).disabled, 'the buttons answer again once the API did').toBe(false);
  });

  it('the sentence of an operation that failed goes when the broker is read in another state', async () => {
    const { fixture, row, button, refresh } = await render({ docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'stopped', added: true })] });
    api.post.mockReturnValueOnce(fail(409, 'Another operation is under way on this local broker.'));
    button('RabbitMQ', 'Start')!.click();
    await refresh();
    expect(words(row('RabbitMQ')!.querySelector('.op-error')), 'the refusal is told in the row').toBe('Another operation is under way on this local broker.');

    fixture.componentInstance.load();
    await refresh();
    expect(row('RabbitMQ')!.querySelector('.op-error'), 'read again in the same state: the sentence stays').not.toBeNull();

    state = { docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'running', added: true, since: '2026-11-24T08:00:00Z' })] };
    fixture.componentInstance.load();
    await refresh();
    expect(row('RabbitMQ')!.querySelector('.op-error'), 'the broker runs now: a sentence about a start that was refused is no longer true').toBeNull();
  });

  it('a reading that fails while a broker is adding does not end the readings: the next one is made and shown', async () => {
    vi.useFakeTimers();
    const { status, refresh, gets } = await render({ docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'adding' })] });
    api.get.mockReturnValueOnce(fail(0));
    await vi.advanceTimersByTimeAsync(2000);
    expect(gets(), 'the reading that failed was made').toBe(2);

    state = { docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'stopped', added: true })] };
    await vi.advanceTimersByTimeAsync(2000);
    await refresh();
    expect(gets(), 'and the next one, 2 seconds later, too').toBe(3);
    expect(status('RabbitMQ'), 'which the screen shows').toBe('Added, stopped. The connection "Local RabbitMQ" is in Connections.');
    vi.useRealTimers();
  });

  it('the state is read every 2 seconds only while a broker is adding or starting', async () => {
    vi.useFakeTimers();
    const { fixture, name, refresh, gets } = await render({ docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'adding' })] });
    expect(gets(), 'read once when the group opened').toBe(1);
    await vi.advanceTimersByTimeAsync(2000);
    expect(gets(), 'read again after 2 seconds while RabbitMQ is adding').toBe(2);
    await vi.advanceTimersByTimeAsync(2000);
    expect(gets(), 'and again 2 seconds later').toBe(3);

    state = { docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'starting' })] };
    await vi.advanceTimersByTimeAsync(2000);
    await refresh();
    await vi.advanceTimersByTimeAsync(2000);
    expect(gets(), 'still read while it is starting').toBe(5);

    state = { docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'stopped' })] };
    await vi.advanceTimersByTimeAsync(2000);
    await refresh();
    const settled = gets();
    await vi.advanceTimersByTimeAsync(10000);
    expect(gets(), 'no reading once no broker is adding or starting').toBe(settled);

    state = { docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'starting' })] };
    fixture.componentInstance.load();
    await refresh();
    name()!.click();
    await refresh();
    const closed = gets();
    await vi.advanceTimersByTimeAsync(6000);
    expect(gets(), 'no reading while the group is closed').toBe(closed);

    name()!.click();
    await refresh();
    const reopened = gets();
    fixture.destroy();
    await vi.advanceTimersByTimeAsync(6000);
    expect(gets(), 'no reading once the group is destroyed').toBe(reopened);
  });

  it('a read that fails is an error with Retry and opens the group', async () => {
    const { el, name, refresh, row, group } = await render(undefined, false);
    const pending = new Subject<LocalBrokersState>();
    api.get.mockReturnValueOnce(pending);
    name()!.click();
    await refresh();
    name()!.click();
    await refresh();
    expect(name()!.getAttribute('aria-expanded'), 'closed again while the read is under way').toBe('false');

    pending.error(new HttpErrorResponse({ status: 500, error: { message: 'The state could not be read.' } }));
    await refresh();
    expect(name()!.getAttribute('aria-expanded'), 'a failed read opens the group').toBe('true');
    expect(words(group()!.querySelector('.group-body [role="alert"]')), 'the error, with the sentence of the API, and Retry')
      .toBe('The local test brokers could not be read. The state could not be read. Retry');
    expect(el.querySelectorAll('.setting-row').length, 'never an empty group: no row is drawn').toBe(0);

    api.get.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 0, error: new ProgressEvent('error') })));
    Array.from(el.querySelectorAll('button')).find(b => words(b) === 'Retry')!.click();
    await refresh();
    expect(words(group()!.querySelector('.group-body [role="alert"]')), 'a network error is a fixed sentence, never the text of the exception')
      .toBe('The local test brokers could not be read. The local API of this app did not answer. Retry');

    Array.from(el.querySelectorAll('button')).find(b => words(b) === 'Retry')!.click();
    await refresh();
    expect(group()!.querySelector('[role="alert"]'), 'Retry that reads clears the error').toBeNull();
    expect(row('RabbitMQ'), 'and draws the brokers').toBeDefined();
  });

  it('an operation that fails shows its sentence in its row', async () => {
    const { row, status, button, refresh } = await render({ docker: 'available', brokers: [servicebus(), rabbitmq({ state: 'stopped' })] });
    api.post.mockReturnValueOnce(fail(409, 'Another operation is under way on this broker. Wait for it to end.'));
    button('RabbitMQ', 'Start')!.click();
    await refresh();
    expect(words(row('RabbitMQ')!.querySelector('.op-error[role="alert"]')), 'a 409 shows the sentence of the API in the row')
      .toBe('Another operation is under way on this broker. Wait for it to end.');
    expect(status('RabbitMQ'), 'the row keeps what the API last said').toBe('Added, stopped. The connection "Local RabbitMQ" is in Connections.');
    expect(row('Azure Service Bus')!.querySelector('[role="alert"]'), 'the other row shows nothing').toBeNull();

    api.post.mockReturnValueOnce(fail(502));
    button('RabbitMQ', 'Start')!.click();
    await refresh();
    expect(words(row('RabbitMQ')!.querySelector('.op-error')), 'a 502 without a sentence is a fixed sentence').toBe('The local API answered 502.');

    api.post.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 0, error: 'TypeError: Failed to fetch at line 42' })));
    button('RabbitMQ', 'Start')!.click();
    await refresh();
    expect(words(row('RabbitMQ')!.querySelector('.op-error')), 'a network error never shows the text of the exception').toBe('The local API of this app did not answer.');
  });

  it('an API without the feature shows no group', async () => {
    const { el, name, refresh } = await render(undefined, false);
    api.get.mockReturnValueOnce(fail(404));
    name()!.click();
    await refresh();
    expect(el.querySelector('section'), 'no group at all').toBeNull();
    expect(el.querySelector('[role="alert"]'), 'and no error').toBeNull();
  });
});
