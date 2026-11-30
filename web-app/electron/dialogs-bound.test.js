const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const app = path.join(__dirname, '..', 'src', 'app');

function sources(folder) {
  return fs.readdirSync(folder, { withFileTypes: true }).flatMap(entry => {
    const file = path.join(folder, entry.name);
    if (entry.isDirectory()) return sources(file);
    return entry.name.endsWith('.ts') && !entry.name.endsWith('.spec.ts') ? [file] : [];
  });
}

const dialogs = sources(app).filter(file => file.endsWith('dialog.component.ts'));

test('the dialogs of the web app are found', () => {
  assert.ok(dialogs.length > 20, `only ${dialogs.length} dialogs were found`);
});

test('no dialog injects a broker service directly: it takes it with injectFor, bound to the connection it was opened for', () => {
  const direct = /inject\(\s*(QueueService|TopicService|SessionService|DefinitionsService|MonitoringService)\s*\)/;
  const offenders = dialogs.filter(file => direct.test(fs.readFileSync(file, 'utf8'))).map(file => path.relative(app, file));

  assert.deepEqual(offenders, []);
});
