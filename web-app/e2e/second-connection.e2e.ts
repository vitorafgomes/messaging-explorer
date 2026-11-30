import { SEED } from './seed';
import { expect, open, shoot, test, treeNode, treeNodeIn } from './fixtures';

test.describe.configure({ mode: 'serial' });

const env = (name: string) => process.env[name] ?? '';

/**
 * Runs after the Azure Service Bus and the RabbitMQ files, which each saved a connection and connected to it. A
 * connect no longer closes the connection before, so both are open here.
 */
test.describe('Several connections open at the same time', () => {
  const card = (page: import('@playwright/test').Page, name: string) => page.locator('.connection-card', { hasText: name });
  const broker = (page: import('@playwright/test').Page) => page.locator('mat-toolbar .broker-name');

  test('both brokers stay connected, each card says so and offers its own Disconnect', async ({ page }) => {
    await open(page, 'connections');

    for (const name of ['orders-servicebus', 'orders-rabbitmq']) {
      await expect(card(page, name).locator('.connected-chip'), `${name} is marked Connected`).toBeVisible();
      await expect(card(page, name).getByRole('button', { name: `Disconnect from ${name}` })).toBeVisible();
    }
    await expect(page.locator('.connected-chip')).toHaveCount(2);
    await expect(page.locator('.summary')).toContainText('2 are connected at the same time.');
    await expect(page.locator('mat-toolbar .open-summary')).toHaveText('2 connected, 2 shown');
    await expect(broker(page), 'with two connected the toolbar names no single broker').toHaveCount(0);

    await page.locator('mat-toolbar .open-summary').click();
    const listed = page.locator('.open-connections-menu [role="menuitemcheckbox"]');
    for (const name of ['orders-servicebus', 'orders-rabbitmq']) {
      await expect(listed.filter({ hasText: name }), `${name} is checked in the list of the toolbar`).toHaveAttribute('aria-checked', 'true');
    }
    await expect(page.locator('.open-connections-menu').getByRole('menuitem', { name: 'Manage connections' })).toBeVisible();
    await shoot(page, 'toolbar-connect-or-disconnect');
    await page.keyboard.press('Escape');
    await shoot(page, 'connections-two-connected');
  });

  test('Open entities on the other connection shows its entities without connecting again, and the first stays open', async ({ page }) => {
    await open(page, 'connections');

    await card(page, 'orders-servicebus').getByRole('button', { name: 'Open entities' }).click();

    await expect(page).toHaveURL(/#\/entities$/);
    await expect(page.locator('.block.working'), 'the app works on the Service Bus now').toContainText('orders-servicebus');
    await expect(treeNode(page, SEED.queue)).toBeVisible();
    await shoot(page, 'entities-after-switching-connection');

    const blocks = page.locator('.block');
    const block = (name: string) => blocks.filter({ hasText: name });
    const head = (name: string) => block(name).locator('button.block-head');
    await expect(blocks, 'one block for each open connection').toHaveCount(2);
    for (const name of ['orders-servicebus', 'orders-rabbitmq']) {
      await expect(head(name)).toHaveAttribute('aria-pressed', 'true');
      await expect(treeNodeIn(block(name), SEED.queue), `the queue of ${name} is listed under its own block, at the same time as the other`).toBeVisible();
    }
    await expect(page.locator('.block.working')).toContainText('orders-servicebus');
    await expect(page.locator('mat-toolbar .open-summary')).toHaveText('2 connected, 2 shown');
    await shoot(page, 'entities-two-blocks');

    await head('orders-rabbitmq').click();
    await expect(head('orders-rabbitmq')).toHaveAttribute('aria-pressed', 'false');
    await expect(block('orders-rabbitmq'), 'nothing is said under a hidden block').not.toContainText('Hidden');
    await expect(treeNodeIn(block('orders-rabbitmq'), SEED.queue)).toBeHidden();
    await expect(treeNodeIn(block('orders-servicebus'), SEED.queue), 'hiding one leaves the other').toBeVisible();
    await expect(page.locator('mat-toolbar .open-summary')).toHaveText('2 connected, 1 shown');
    await expect(page.locator('.block.working'), 'hiding switched nothing').toContainText('orders-servicebus');
    await shoot(page, 'entities-one-block-hidden');
    await head('orders-rabbitmq').click();
    await expect(treeNodeIn(block('orders-rabbitmq'), SEED.queue)).toBeVisible();

    await treeNodeIn(block('orders-rabbitmq'), SEED.queue).click();
    await expect(page.locator('.block.working'), 'picking an entity of the other block makes the app work on its connection').toContainText('orders-rabbitmq');
    await expect(page.locator('.entity-header, h1').filter({ hasText: SEED.queue }).first()).toBeVisible();
    await treeNodeIn(block('orders-servicebus'), SEED.queue).click();
    await expect(page.locator('.block.working')).toContainText('orders-servicebus');

    await open(page, 'connections');
    await expect(page.locator('.connected-chip'), 'switching closed neither').toHaveCount(2);
  });

  test('going to Monitoring or to Connections and back to Entities, with nothing changed, reads no tree from a broker again', async ({ page }) => {
    await open(page, 'entities');
    const blocks = page.locator('.block');
    const nav = (name: string) => page.locator('mat-toolbar a.nav-link', { hasText: name });
    for (const name of ['orders-servicebus', 'orders-rabbitmq']) {
      await expect(treeNodeIn(blocks.filter({ hasText: name }), SEED.queue)).toBeVisible();
    }
    await expect(page.getByText('Loading entities')).toHaveCount(0);
    await page.waitForLoadState('networkidle');
    const treeReads: string[] = [];
    page.on('request', request => {
      const path = new URL(request.url()).pathname;
      if (/\/(queues|topics)(\/[^/]+\/subscriptions)?\/?$/.test(path)) treeReads.push(path);
    });

    for (const away of ['Monitoring', 'Connections']) {
      await nav(away).click();
      await expect(blocks).toHaveCount(0);
      await nav('Entities').click();
      for (const name of ['orders-servicebus', 'orders-rabbitmq']) {
        await expect(treeNodeIn(blocks.filter({ hasText: name }), SEED.queue), `back from ${away}, ${name} shows its entities at once`).toBeVisible();
      }
      await expect(page.getByText('Loading entities')).toHaveCount(0);
    }
    await page.waitForLoadState('networkidle');

    expect(treeReads, 'no list of queues, topics or subscriptions was asked again').toStrictEqual([]);

    await expect(page.getByRole('button', { name: 'Refresh entities' }), 'one Refresh for every block').toHaveCount(1);
    await page.getByRole('button', { name: 'Refresh entities' }).click();
    await expect.poll(() => treeReads.length, 'Refresh still reads the broker').toBeGreaterThan(0);

    const working = (await page.locator('.block.working').textContent()) ?? '';
    const other = working.includes('orders-servicebus') ? 'orders-rabbitmq' : 'orders-servicebus';
    await nav('Connections').click();
    await page.waitForLoadState('networkidle');
    treeReads.length = 0;
    await card(page, other).getByRole('button', { name: 'Open entities' }).click();
    await expect(page.locator('.block.working'), 'the other connection is the one the app works on now').toContainText(other);
    await expect.poll(() => treeReads.length, 'a connection that became the working one is read again, so the bell and the counts are its own').toBeGreaterThan(0);
    await expect(treeNodeIn(blocks.filter({ hasText: other }), SEED.queue)).toBeVisible();
  });

  test('Monitoring lists both connected brokers with their own counts, and Show switches the screen to the other', async ({ page }) => {
    await open(page, 'monitoring');
    const section = page.getByRole('region', { name: 'Connected brokers' });
    const row = (name: string) => section.locator('tbody tr', { hasText: name });

    await expect(section.locator('h3')).toHaveText('Connected brokers (2)');
    for (const name of ['orders-servicebus', 'orders-rabbitmq']) {
      await expect(row(name).locator('td').nth(1), `${name} shows a count read from its own broker`).toHaveText(/^[\d,]+$/, { timeout: 45_000 });
    }
    const shownRow = section.locator('tbody tr').filter({ hasText: 'Shown below' });
    const shown = (await shownRow.locator('strong').textContent()) ?? '';
    const other = section.locator('tbody tr').filter({ hasNotText: 'Shown below' });
    await expect(other).toHaveCount(1);
    await shoot(page, 'monitoring-connected-brokers');

    await other.getByRole('button', { name: /^Show / }).click();

    await expect(shownRow.locator('strong'), 'the screen shows the other broker now').not.toHaveText(shown);
    await expect(shownRow).toHaveCount(1);
    await section.getByRole('button', { name: /^Show / }).click();
    await expect(shownRow.locator('strong'), 'and back to the one it showed first').toHaveText(shown);
    await open(page, 'connections');
    await expect(page.locator('.connected-chip'), 'Show closed neither').toHaveCount(2);
  });

  test('Disconnect closes one connection and leaves the other; closing the last leaves the app disconnected', async ({ page }) => {
    await open(page, 'connections');

    await card(page, 'orders-rabbitmq').getByRole('button', { name: 'Disconnect from orders-rabbitmq' }).click();

    await expect(page.locator('.connected-chip')).toHaveCount(1);
    await expect(card(page, 'orders-servicebus').locator('.connected-chip')).toBeVisible();
    await expect(card(page, 'orders-rabbitmq').getByRole('button', { name: 'Connect to orders-rabbitmq' })).toBeVisible();
    await expect(broker(page), 'with one left the toolbar names it again, and it is the Service Bus').not.toContainText(`localhost:${env('E2E_RABBIT_AMQP_PORT')}`);
    await expect(broker(page)).not.toHaveText('Disconnected');
    await expect(page.locator('.summary')).toContainText('1 is connected.');

    await card(page, 'orders-servicebus').getByRole('button', { name: 'Disconnect from orders-servicebus' }).click();

    await expect(page.locator('.connected-chip')).toHaveCount(0);
    await expect(broker(page)).toHaveText('Disconnected');
  });
});
