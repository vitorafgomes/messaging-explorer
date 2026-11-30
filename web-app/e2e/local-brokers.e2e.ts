import { Page, Route } from '@playwright/test';
import { expect, open, shoot, test } from './fixtures';

/**
 * The group "Local test brokers" of Settings against a fake of its five routes: no test adds, starts or removes a
 * real container. An add or a start is seen as under way at the next read and done at the read after it, as the
 * API answers while Docker works.
 */
type Broker = { id: string; name: string; state: string; added: boolean; failure: string | null; failurePort: number | null; message: string | null; since: string | null; connectionId: string; needsLicense: boolean; licenseAccepted: boolean };

async function fakeLocalBrokers(page: Page, docker = 'notAsked') {
  const brokers: Broker[] = [
    { id: 'servicebus', name: 'Local Service Bus', state: 'notAdded', added: false, failure: null, failurePort: null, message: null, since: null, connectionId: 'local-servicebus', needsLicense: true, licenseAccepted: false },
    { id: 'rabbitmq', name: 'Local RabbitMQ', state: 'notAdded', added: false, failure: null, failurePort: null, message: null, since: null, connectionId: 'local-rabbitmq', needsLicense: false, licenseAccepted: false },
  ];
  const state = { docker };
  /** What a broker under way becomes at the next read. */
  const next: Record<string, string> = {};
  const sent: string[] = [];
  await page.route('**/api/local-brokers**', async (route: Route) => {
    const request = route.request();
    const [, id, verb] = new URL(request.url()).pathname.split('/api/local-brokers')[1].split('/');
    const broker = brokers.find(b => b.id === id);
    if (request.method() === 'GET') {
      const answer = JSON.stringify({ docker: state.docker, brokers });
      for (const b of brokers) if (next[b.id]) { b.state = next[b.id]; b.added = true; b.since = b.state === 'running' ? new Date().toISOString() : null; delete next[b.id]; }
      return route.fulfill({ status: 200, contentType: 'application/json', body: answer });
    }
    sent.push(`${request.method()} ${id}${verb ? '/' + verb : ''} ${request.postData() ?? ''}`.trim());
    if (!broker) return route.fulfill({ status: 404, contentType: 'application/json', body: '{"message":"There is no local broker of that name."}' });
    if (state.docker === 'notFound') return route.fulfill({ status: 202 });
    if (request.method() === 'DELETE') { broker.state = 'notAdded'; broker.added = false; return route.fulfill({ status: 204 }); }
    if (verb === 'stop') { broker.state = 'stopped'; broker.since = null; return route.fulfill({ status: 204 }); }
    state.docker = 'available';
    broker.state = verb === 'start' ? 'starting' : 'adding';
    next[broker.id] = verb === 'start' ? 'running' : 'stopped';
    return route.fulfill({ status: 202 });
  });
  return { sent, state };
}

async function openGroup(page: Page) {
  await open(page, 'settings');
  const name = page.getByRole('button', { name: 'Local test brokers', exact: true });
  await expect(name, 'the group starts closed').toHaveAttribute('aria-expanded', 'false');
  await name.click();
  await expect(name).toHaveAttribute('aria-expanded', 'true');
  return page.locator('section[aria-label="Local test brokers"]');
}

const row = (page: Page, name: string) => page.locator('section[aria-label="Local test brokers"] .setting-row', { has: page.locator('.row-label', { hasText: new RegExp(`^${name}$`) }) });

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => Object.assign((window as any).electronAPI, { platform: 'linux' }));
});

test.describe('Local test brokers', () => {
  test('RabbitMQ is added, started, stopped and removed after the confirmation, against a fake of the API', async ({ page }) => {
    const { sent } = await fakeLocalBrokers(page);
    const group = await openGroup(page);
    const rabbit = row(page, 'RabbitMQ');
    await expect(rabbit.locator('.status')).toHaveText('Not added.');
    await expect(row(page, 'Azure Service Bus').locator('.status')).toHaveText('Not added. Accept the license below to add it.');
    await expect(row(page, 'Azure Service Bus').getByRole('button', { name: 'Add a local Azure Service Bus to Docker' })).toBeDisabled();
    await shoot(page, 'local-brokers-not-added');

    await rabbit.getByRole('button', { name: 'Add a local RabbitMQ to Docker' }).click();
    await expect(rabbit.locator('.status')).toHaveText('Adding: downloading the images and creating the containers. This can take a few minutes.');
    await expect(rabbit.locator('.status')).toHaveText('Added, stopped. The connection "Local RabbitMQ" is in Connections.');
    await expect(group.locator('.docker-line'), 'Docker is named once it was asked').toHaveText('Docker is running on this computer.');

    await rabbit.getByRole('button', { name: 'Start the local RabbitMQ' }).click();
    await expect(rabbit.locator('.status')).toHaveText('Starting: waiting for the broker to answer.');
    await expect(rabbit.locator('.status')).toHaveText(/^Running since \d\d:\d\d\. The connection "Local RabbitMQ" is in Connections\.$/);
    await shoot(page, 'local-brokers-running');

    await rabbit.getByRole('button', { name: 'Stop the local RabbitMQ' }).click();
    await expect(rabbit.locator('.status')).toHaveText('Added, stopped. The connection "Local RabbitMQ" is in Connections.');

    await rabbit.getByRole('button', { name: 'Remove the local RabbitMQ and its data' }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toContainText('Its containers and its data are deleted. The connection "Local RabbitMQ" and the downloaded images stay.');
    expect(sent.filter(s => s.startsWith('DELETE')), 'nothing is deleted before the confirmation').toEqual([]);
    await dialog.getByRole('button', { name: 'Remove' }).click();
    await expect(rabbit.locator('.status')).toHaveText('Not added.');
    expect(sent, 'what the screen sent, in order').toEqual(['POST rabbitmq', 'POST rabbitmq/start', 'POST rabbitmq/stop', 'DELETE rabbitmq']);
  });

  test('without Docker the group says how to install it', async ({ page }) => {
    await fakeLocalBrokers(page, 'notFound');
    const group = await openGroup(page);
    await expect(group.locator('.docker-line')).toHaveText('Docker was not found on this computer, or it is not running.');
    await expect(group.getByRole('link', { name: 'Install Docker' })).toHaveAttribute('href', 'https://docs.docker.com/desktop/setup/install/linux/');
    await shoot(page, 'local-brokers-no-docker');
  });
});
