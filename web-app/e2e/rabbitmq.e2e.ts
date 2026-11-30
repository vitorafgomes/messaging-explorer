import { RABBIT_USER, SEED } from './seed';
import { expect, messageBodies, messagesDialog, open, openSubscription, shoot, test, treeNode } from './fixtures';

test.describe.configure({ mode: 'serial' });

const env = (name: string) => process.env[name] ?? '';
const seededCount = String(SEED.activeBodies.length);
const countAfterSend = String(SEED.activeBodies.length + 1);

test.describe('RabbitMQ', () => {
  test('adds a connection and connects to it', async ({ page }) => {
    await open(page, 'connections');
    await page.getByRole('button', { name: 'Add Connection' }).click();
    await page.getByLabel('Connection Name').fill('orders-rabbitmq');
    await page.getByLabel('Provider Type').click();
    await page.getByRole('option', { name: 'RabbitMQ' }).click();
    await page.getByLabel('Host Name').fill('localhost');
    await page.getByLabel('Port', { exact: true }).fill(env('E2E_RABBIT_AMQP_PORT'));
    await page.getByLabel('Username').fill(RABBIT_USER);
    await page.getByLabel('Password').fill(env('E2E_RABBIT_PASSWORD'));
    await page.getByLabel('Management Port').fill(env('E2E_RABBIT_MANAGEMENT_PORT'));
    await shoot(page, 'connection-dialog-rabbitmq');
    await page.getByRole('button', { name: 'Save' }).click();

    const card = page.locator('.connection-card', { hasText: 'orders-rabbitmq' });
    await expect(card.getByRole('heading', { name: 'orders-rabbitmq' })).toBeVisible();
    await shoot(page, 'connections-saved');

    await card.getByRole('button', { name: 'Connect' }).click();
    await expect(page).toHaveURL(/#\/entities$/);
    await expect(page.locator('.block.working'), 'the Service Bus is still open, so the block of RabbitMQ is the one the app works on').toContainText(`localhost:${env('E2E_RABBIT_AMQP_PORT')}`);
    for (const name of [SEED.queue, `${SEED.queue}.dlq`, SEED.topic]) {
      await expect(treeNode(page, name)).toBeVisible();
    }
    await expect(treeNode(page, SEED.subscription), 'a queue bound to an exchange is not listed under Queues').toHaveCount(0);
    await shoot(page, 'entities-rabbitmq');
  });

  test('the connection card names the provider and the broker it points at', async ({ page }) => {
    await open(page, 'connections');
    const card = page.locator('.connection-card', { hasText: 'orders-rabbitmq' });
    await expect(card).toContainText('RabbitMQ', { timeout: 5000 });
    await expect(card).toContainText(`localhost:${env('E2E_RABBIT_AMQP_PORT')}`, { timeout: 5000 });
  });

  test('opens a queue and shows its message count', async ({ page }) => {
    await open(page, 'entities');
    await treeNode(page, SEED.queue).click();
    await expect(page.locator('.entity-title h2')).toHaveText(SEED.queue);
    await expect(page.locator('.stat-card', { has: page.locator('.stat-label', { hasText: /^Active$/ }) }).locator('.stat-value')).toHaveText(seededCount);
    await shoot(page, 'queue-rabbitmq');
    await page.getByRole('button', { name: 'Auto resubmit' }).click();
    await expect(page.locator('mat-dialog-container')).toBeVisible();
    await shoot(page, 'dlg-auto-resubmit-rabbitmq');
    await page.locator('mat-dialog-container').getByRole('button', { name: 'Cancel' }).click();
  });

  test('a queue bound to an exchange is listed once, under the exchange, and its binding opens it as a queue', async ({ page }) => {
    await open(page, 'entities');
    await expect(treeNode(page, SEED.subscription), 'the bound queue is not listed under Queues').toHaveCount(0);
    await openSubscription(page, SEED.topic, SEED.subscription);
    await expect(page.locator('.entity-title h2')).toHaveText(SEED.subscription);
    await expect(page.locator('.entity-title')).toContainText('Queue');
    const binding = page.locator('.tree-children .node-binding', { has: page.locator('.node-name', { hasText: SEED.subscription }) });
    await expect(binding, 'the binding row of the queue that opened is the selected one').toHaveAttribute('aria-current', 'true');
    await shoot(page, 'binding-rabbitmq');
  });

  test('peeks the messages of a queue and its dead-letter queue', async ({ page }) => {
    await open(page, 'entities');
    await treeNode(page, SEED.queue).click();
    await page.getByRole('button', { name: 'View Messages' }).click();

    const dialog = messagesDialog(page);
    await expect(dialog).toContainText(`Messages: ${SEED.queue}`);
    await expect(dialog.getByRole('button', { name: /Active Messages/ })).toContainText(seededCount);
    await expect(messageBodies(page).first()).toHaveText(SEED.activeBodies[0]);
    await shoot(page, 'messages-active-rabbitmq');

    await dialog.getByRole('button', { name: /Dead Letter/ }).click();
    await expect(messageBodies(page).first()).toHaveText(SEED.deadLetterBodies[0]);
    await shoot(page, 'messages-deadletter-rabbitmq');

    await messageBodies(page).first().click();
    const body = dialog.locator('.message-detail pre.body-content');
    await expect(body, 'the whole body is on screen when a message is opened').toBeInViewport({ ratio: 1 });
    expect(await body.evaluate(el => el.clientHeight >= el.scrollHeight && el.clientHeight >= 64), 'the body box is as tall as the body, never squeezed').toBe(true);
    await shoot(page, 'message-details-rabbitmq');
  });

  test('peek lists each message of the queue once', async ({ page }) => {
    await open(page, 'entities');
    await treeNode(page, SEED.queue).click();
    await page.getByRole('button', { name: 'View Messages' }).click();
    await expect(messageBodies(page).first()).toBeVisible();
    await expect(messageBodies(page)).toHaveText(SEED.activeBodies, { timeout: 5000 });
  });

  test('sends a message to a queue and sees the queue count grow', async ({ page }) => {
    await open(page, 'entities');
    await treeNode(page, SEED.queue).click();
    const active = page.locator('.stat-card', { has: page.locator('.stat-label', { hasText: /^Active$/ }) }).locator('.stat-value');
    await expect(active).toHaveText(seededCount);

    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await page.getByPlaceholder('{"key": "value"}').fill('{"orderId":"order-2001"}');
    await shoot(page, 'send-message-dialog-rabbitmq');
    await page.locator('mat-dialog-container').getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByText('Message sent successfully!')).toBeVisible();

    await expect(async () => {
      await treeNode(page, SEED.queue).click();
      await expect(active).toHaveText(countAfterSend, { timeout: 2000 });
    }).toPass({ timeout: 30_000 });
    await shoot(page, 'queue-after-send-rabbitmq');
  });

  test('the Connections screen lists the connection while the toolbar shows it connected', async ({ page }) => {
    await open(page, 'entities');
    await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Connections' }).click();
    await expect(page.getByRole('heading', { name: 'Connections', level: 1 })).toBeVisible();
    const card = page.locator('.connection-card', { hasText: 'orders-rabbitmq' });
    await expect(card.getByRole('heading', { name: 'orders-rabbitmq' })).toBeVisible();
    await expect(card.locator('.connected-chip')).toBeVisible();
    await expect(page.locator('mat-toolbar .open-summary'), 'two are open, so the toolbar counts them').toHaveText('2 connected, 2 shown');
    await shoot(page, 'connections-connected');
  });

  test('the Connections screen marks the active connection after navigating back to it', async ({ page }) => {
    await open(page, 'connections');
    const card = page.locator('.connection-card', { hasText: 'orders-rabbitmq' });
    await expect(card.locator('.badge', { hasText: 'Connected' })).toBeVisible({ timeout: 5000 });
  });

  test('the Queues and Topics screens list the seeded entities', async ({ page }) => {
    await open(page, 'queues');
    await expect(page.getByText(SEED.queue, { exact: true })).toBeVisible();
    await shoot(page, 'queues-rabbitmq');
    await open(page, 'topics');
    await expect(page.getByText(SEED.topic, { exact: true })).toBeVisible();
    await shoot(page, 'topics-rabbitmq');
  });

  test('the Monitoring screen shows the queues and subscriptions with their counts', async ({ page }) => {
    await open(page, 'monitoring');
    await expect(page.getByRole('heading', { name: 'Monitoring', exact: true })).toBeVisible();
    const ordersRow = page.locator('tr', { has: page.locator('td:first-child', { hasText: new RegExp(`^${SEED.queue}$`) }) });
    await expect(ordersRow, 'the API polls the broker every 30 seconds').toBeVisible({ timeout: 45_000 });
    await expect(async () => {
      await page.getByRole('button', { name: 'Refresh' }).click();
      await expect(ordersRow.locator('td').nth(1)).toHaveText(countAfterSend, { timeout: 2000 });
    }).toPass({ timeout: 60_000 });
    await expect(page.getByText('Subscriptions (1)')).toBeVisible();
    await shoot(page, 'monitoring-rabbitmq');
  });

  test('purges the active messages of a queue only once its name is typed', async ({ page }) => {
    await open(page, 'entities');
    await treeNode(page, SEED.queue).click();
    await page.locator('.entity-actions, .entity-header, body').getByRole('button', { name: 'More actions' }).first().click();
    await page.getByRole('menuitem', { name: /Purge active messages/ }).click();

    const confirm = page.locator('mat-dialog-container', { hasText: 'Purge active messages?' });
    await expect(confirm).toBeVisible();
    const purge = confirm.getByRole('button', { name: /^Purge \d+ messages?$/ });
    await expect(purge, 'disabled until the name is typed').toBeDisabled();
    await confirm.getByLabel('Type the queue name to confirm').fill('Orders');
    await expect(purge, 'a name that differs in case does not confirm').toBeDisabled();
    await confirm.getByLabel('Type the queue name to confirm').fill(SEED.queue);
    await shoot(page, 'purge-confirm-rabbitmq');
    await purge.click();
    await expect(page.getByText('Messages purged successfully')).toBeVisible();

    await page.getByRole('button', { name: 'View messages' }).click();
    await expect(messagesDialog(page)).toContainText('No active messages');
  });

  test('the Monitoring screen says what the broker counted and lists what this app did', async ({ page }) => {
    await open(page, 'monitoring');
    const processed = page.getByRole('region', { name: 'Processed' });
    await expect(processed, 'the API polls the broker every 30 seconds').toBeVisible({ timeout: 45_000 });
    await expect(processed.getByRole('heading')).toHaveText('Processed, last 24 hours');
    await expect(processed).toContainText('Counted by the broker');
    await expect(processed).toContainText('acknowledged deliveries, ');
    await expect(processed).toContainText('Done by this app');
    await expect(processed).toContainText("This app's own record. 0 left behind.");
    await expect(processed).toContainText('With the history off in Settings, Data, these numbers cover only this session.');
    await expect(processed.getByRole('img', { name: /^Bars for each of the last 24 hours/ })).toBeVisible();

    const table = page.getByRole('table', { name: 'What this app did' });
    await expect(table.getByRole('columnheader')).toHaveText(['When', 'Operation', 'Entity', 'Messages', 'Left behind', 'Result']);
    const rows = (operation: string) => table.getByRole('row')
      .filter({ has: page.locator('td:nth-child(2)', { hasText: new RegExp(`^${operation}$`) }) })
      .filter({ has: page.locator('td:nth-child(3)', { hasText: new RegExp(`^${SEED.queue}$`) }) });
    await expect(rows('Purge').getByRole('cell'), 'the purge says how many messages waited, read from the broker before it ran')
      .toHaveText([/^(Today|Yesterday) \d\d:\d\d$/, 'Purge', SEED.queue, countAfterSend, '0', 'Done, confirmed by typing the name']);
    await expect(async () => {
      const counts = await rows('Send').locator('td:nth-child(4)').allTextContents();
      expect(counts.reduce((sum, count) => sum + Number(count), 0), 'at least the seeded sends and the one sent from the screen; the seeding of the other broker sends to a queue of this name too')
        .toBeGreaterThanOrEqual(SEED.activeBodies.length + 1);
    }).toPass();
    await processed.scrollIntoViewIfNeeded();
    await shoot(page, 'monitoring-operations-rabbitmq');
  });

  test('with the history on, an operation is written to the file and read back from it, and turning it off deletes it', async ({ page }) => {
    const openData = async () => {
      const data = page.getByRole('button', { name: 'Data', exact: true });
      if ((await data.getAttribute('aria-expanded')) !== 'true') await data.click();
    };
    await open(page, 'settings');
    await openData();
    await page.getByTestId('history').getByRole('checkbox', { name: 'Keep a history on this computer' }).click();
    const block = page.getByTestId('history-block');
    await expect(block).toContainText('history.db');
    await expect(block.getByRole('radio', { name: '7 days' })).toBeChecked();

    await open(page, 'entities');
    await treeNode(page, SEED.queue).click();
    await page.getByRole('button', { name: 'Send', exact: true }).click();
    await page.getByPlaceholder('{"key": "value"}').fill('{"orderId":"order-3001"}');
    await page.locator('mat-dialog-container').getByRole('button', { name: 'Send', exact: true }).click();
    await expect(page.getByText('Message sent successfully!')).toBeVisible();

    await open(page, 'monitoring');
    const table = page.getByRole('table', { name: 'What this app did' });
    await expect(table.locator('tbody tr').getByRole('cell'), 'the table now reads the file, which holds only what ran since the history was turned on')
      .toHaveText([/^(Today|Yesterday) \d\d:\d\d$/, 'Send', SEED.queue, '1', '0', /^Done/], { timeout: 45_000 });

    await open(page, 'settings');
    await openData();
    await expect(page.getByTestId('history-holds')).toContainText('1 operation and ');
    await page.getByTestId('history').getByRole('checkbox', { name: 'Keep a history on this computer' }).click();
    const confirm = page.getByRole('dialog');
    await expect(confirm).toContainText('Turn the Monitoring history off?');
    await expect(confirm).toContainText('No broker is touched.');
    await confirm.getByRole('button', { name: 'Turn off and delete' }).click();
    await expect(page.getByTestId('history-block')).toHaveCount(0);
    await expect(page.getByTestId('history').getByRole('checkbox', { name: 'Keep a history on this computer' })).not.toBeChecked();
  });
});
