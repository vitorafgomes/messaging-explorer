import { NO_ERRORS_SCHEMA, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BehaviorSubject, of, throwError } from 'rxjs';
import { ConnectionGroupService, ConnectionService } from '../../core/services';
import { ConnectionBlocksComponent } from './connection-blocks.component';
import { EntitiesTreeComponent } from './entities-tree.component';

describe('ConnectionBlocksComponent: Entities shows one block for each open connection', () => {
  const text = (e: Element | null) => (e?.textContent ?? '').replace(/\s+/g, ' ').trim();
  let connections: {
    open: ReturnType<typeof signal<{ connectionId: string; target: string; providerType: string; active: boolean }[]>>;
    connectionStatus$: BehaviorSubject<unknown>;
    currentConnectionId: string | null;
    getConnections: ReturnType<typeof vi.fn>;
    activate: ReturnType<typeof vi.fn>;
    refreshOpen: ReturnType<typeof vi.fn>;
  };

  const trees = (el: HTMLElement) => Array.from(el.querySelectorAll('.block-tree:not([hidden]) app-entities-tree')).map(t => (t as unknown as { connectionId?: string }).connectionId ?? t.getAttribute('ng-reflect-connection-id'));

  beforeEach(() => localStorage.removeItem('entities-hidden-connections'));
  afterEach(() => localStorage.removeItem('entities-hidden-connections'));

  function render(open: { connectionId: string; target: string }[], active: string | null) {
    connections = {
      open: signal(open.map(o => ({ ...o, providerType: 'AzureServiceBus', active: o.connectionId === active }))),
      connectionStatus$: new BehaviorSubject<unknown>({ connected: !!active }),
      currentConnectionId: active,
      getConnections: vi.fn(() => of([
        { id: 'c1', name: 'orders-prod', environmentId: 'g-prod' }, { id: 'c2', name: 'orders-dev', environmentId: 'g-dev' }, { id: 'c3', name: 'local' }
      ])),
      activate: vi.fn(() => of({ connected: true })),
      refreshOpen: vi.fn()
    };
    TestBed.configureTestingModule({
      providers: [
        { provide: ConnectionService, useValue: connections },
        { provide: ConnectionGroupService, useValue: { getGroups: () => of([{ id: 'g-prod', name: 'Production', type: 'environment', isProduction: true }, { id: 'g-dev', name: 'Development', type: 'environment' }]) } }
      ]
    });
    TestBed.overrideComponent(ConnectionBlocksComponent, { remove: { imports: [EntitiesTreeComponent] }, add: { schemas: [NO_ERRORS_SCHEMA] } });
    const fixture = TestBed.createComponent(ConnectionBlocksComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const heads = () => Array.from(el.querySelectorAll<HTMLButtonElement>('button.block-head'));
    return { fixture, el, heads };
  }

  it('with several open, one filter and one Refresh above the blocks serve them all, as the artboard draws it', () => {
    const { fixture, el } = render([{ connectionId: 'c1', target: 'prod.example.net' }, { connectionId: 'c2', target: 'dev.example.net' }], 'c2');
    const all = () => Array.from(el.querySelectorAll('app-entities-tree')) as unknown as { sharedFilter?: string; refreshAt?: number }[];
    const filter = el.querySelector<HTMLInputElement>('.blocks-header input[aria-label="Filter entities by name"]')!;
    const refresh = el.querySelector<HTMLButtonElement>('.blocks-header button[aria-label="Refresh entities"]')!;

    expect(el.querySelectorAll('.blocks-header input, .blocks-header button')).toHaveLength(2);
    expect(all().map(t => [t.sharedFilter, t.refreshAt]), 'every tree follows the one filter, and none is told to read yet').toStrictEqual([['', 0], ['', 0]]);

    filter.value = 'ord';
    filter.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(all().map(t => t.sharedFilter)).toStrictEqual(['ord', 'ord']);

    refresh.click();
    fixture.detectChanges();
    expect(all().map(t => t.refreshAt), 'Refresh tells every tree to read again, the hidden ones too').toStrictEqual([1, 1]);
  });

  it('with one connection open it draws the tree alone, as it always did', () => {
    const { el, heads } = render([{ connectionId: 'c1', target: 'prod.example.net' }], 'c1');

    expect(heads()).toHaveLength(0);
    expect(el.querySelectorAll('app-entities-tree')).toHaveLength(1);
    expect(el.querySelector('.blocks-header'), 'the tree keeps its own filter and Refresh').toBeNull();
    expect((el.querySelector('app-entities-tree') as unknown as { sharedFilter?: string }).sharedFilter).toBeUndefined();
  });

  it('with several open, each has a block with its environment, its name and its broker, and under each the tree of its own connection', () => {
    const { el, heads } = render([{ connectionId: 'c1', target: 'prod.example.net' }, { connectionId: 'c2', target: 'dev.example.net' }, { connectionId: 'c3', target: 'localhost:5682' }], 'c2');

    const parts = (h: Element) => [text(h.querySelector('app-environment-chip')), text(h.querySelector('strong')), text(h.querySelector('.block-target')), text(h.querySelector(':scope > mat-icon'))];
    expect(heads().map(parts)).toStrictEqual([
      ['warning PRODUCTION', 'orders-prod', 'prod.example.net', 'visibility'],
      ['DEVELOPMENT', 'orders-dev', 'dev.example.net', 'visibility'],
      ['NO ENVIRONMENT', 'local', 'localhost:5682', 'visibility']
    ]);
    expect(heads().map(h => [h.getAttribute('aria-pressed'), h.getAttribute('aria-label'), h.getAttribute('title')])).toStrictEqual([
      ['true', 'Hide the entities of orders-prod', 'Hide'], ['true', 'Hide the entities of orders-dev', 'Hide'], ['true', 'Hide the entities of local', 'Hide']
    ]);
    expect(trees(el), 'every block shows the tree of its own connection, at the same time').toStrictEqual(['c1', 'c2', 'c3']);
    expect(Array.from(el.querySelectorAll('.block')).map(b => b.classList.contains('working')), 'the one the app works on is marked').toStrictEqual([false, true, false]);
  });

  it('the head of a block hides its entities and shows them again, with no sentence under a hidden block; nothing is disconnected or switched', () => {
    const { fixture, el, heads } = render([{ connectionId: 'c1', target: 'prod.example.net' }, { connectionId: 'c2', target: 'dev.example.net' }], 'c2');

    heads()[0].click();
    fixture.detectChanges();
    const hidden = { trees: trees(el), pressed: heads()[0].getAttribute('aria-pressed'), label: heads()[0].getAttribute('aria-label'), icon: text(heads()[0].querySelector(':scope > mat-icon')), said: text(el.querySelectorAll('.block')[0]).includes('Hidden') };
    heads()[0].click();
    fixture.detectChanges();

    expect(hidden).toStrictEqual({ trees: ['c2'], pressed: 'false', label: 'Show the entities of orders-prod', icon: 'visibility_off', said: false });
    expect(trees(el)).toStrictEqual(['c1', 'c2']);
    expect(connections.activate).not.toHaveBeenCalled();
  });

  it('hiding and showing a block keeps its tree as it was read: nothing is read from the broker again', () => {
    const { fixture, el, heads } = render([{ connectionId: 'c1', target: 'prod.example.net' }, { connectionId: 'c2', target: 'dev.example.net' }], 'c2');
    const drawn = Array.from(el.querySelectorAll('app-entities-tree'));

    heads()[0].click();
    fixture.detectChanges();
    const whileHidden = Array.from(el.querySelectorAll('app-entities-tree'));
    heads()[0].click();
    fixture.detectChanges();

    const after = Array.from(el.querySelectorAll('app-entities-tree'));
    expect(whileHidden.length, 'the tree stays, out of sight').toBe(drawn.length);
    drawn.forEach((tree, i) => {
      expect(whileHidden[i] === tree, 'the tree stays, out of sight').toBe(true);
      expect(after[i] === tree, 'the same tree is shown again, not a new one').toBe(true);
    });
  });

  it('what is hidden is remembered on this computer per connection', () => {
    const first = render([{ connectionId: 'c1', target: 'prod.example.net' }, { connectionId: 'c2', target: 'dev.example.net' }], 'c2');
    first.heads()[1].click();
    first.fixture.detectChanges();
    TestBed.resetTestingModule();

    const again = render([{ connectionId: 'c1', target: 'prod.example.net' }, { connectionId: 'c2', target: 'dev.example.net' }], 'c2');

    expect(trees(again.el)).toStrictEqual(['c1']);
    expect(again.heads().map(h => h.getAttribute('aria-pressed'))).toStrictEqual(['true', 'false']);
  });

  it('making another connection the one the app works on leaves every tree where it is and moves the mark', () => {
    const { fixture, el } = render([{ connectionId: 'c1', target: 'prod.example.net' }, { connectionId: 'c2', target: 'dev.example.net' }], 'c2');
    const before = Array.from(el.querySelectorAll('app-entities-tree'));

    connections.currentConnectionId = 'c1';
    connections.connectionStatus$.next({ connected: true });
    fixture.detectChanges();

    expect(Array.from(el.querySelectorAll('app-entities-tree')), 'no tree is drawn again').toStrictEqual(before);
    expect(Array.from(el.querySelectorAll('.block')).map(b => b.classList.contains('working'))).toStrictEqual([true, false]);
  });

  it('when the names cannot be read, a block shows its broker in place of a name and no environment is guessed', () => {
    const { fixture, el, heads } = render([{ connectionId: 'c1', target: 'prod.example.net' }], 'c1');
    connections.getConnections.mockReturnValue(throwError(() => new Error('500')));
    connections.open.set([{ connectionId: 'c1', target: 'prod.example.net', providerType: 'AzureServiceBus', active: true }, { connectionId: 'c2', target: 'dev.example.net', providerType: 'AzureServiceBus', active: false }]);
    fixture.detectChanges();

    expect(heads().map(h => text(h.querySelector('strong')))).toStrictEqual(['prod.example.net', 'dev.example.net']);
    expect(el.querySelectorAll('app-environment-chip')).toHaveLength(0);
  });
});
