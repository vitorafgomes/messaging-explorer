import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, throwError } from 'rxjs';
import { ConnectionService } from '../../core/services';
import { OpenConnectionsMenuComponent } from './open-connections-menu.component';

describe('OpenConnectionsMenuComponent: the count of the toolbar opens a list to connect or disconnect in place', () => {
  const text = (e: Element | null) => (e?.textContent ?? '').replace(/\s+/g, ' ').trim();
  let connections: {
    open: ReturnType<typeof signal<{ connectionId: string | null }[]>>;
    getConnections: ReturnType<typeof vi.fn>;
    connect: ReturnType<typeof vi.fn>;
    disconnectOne: ReturnType<typeof vi.fn>;
    refreshOpen: ReturnType<typeof vi.fn>;
  };
  let snack: { open: ReturnType<typeof vi.fn> };

  function render() {
    connections = {
      open: signal([{ connectionId: 'c1' }, { connectionId: 'c2' }]),
      getConnections: vi.fn(() => of([
        { id: 'c1', name: 'orders-prod', namespace: 'prod.example.net' }, { id: 'c2', name: 'orders-dev', namespace: 'dev.example.net' }, { id: 'c3', name: 'orders-test', namespace: 'test.example.net' }
      ])),
      connect: vi.fn(() => of({ connected: true, namespace: 'test.example.net' })),
      disconnectOne: vi.fn(() => of(null)),
      refreshOpen: vi.fn()
    };
    snack = { open: vi.fn() };
    TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: ConnectionService, useValue: connections }, { provide: MatSnackBar, useValue: snack }] });
    const fixture = TestBed.createComponent(OpenConnectionsMenuComponent);
    fixture.componentRef.setInput('summary', '2 connected, 2 shown');
    fixture.detectChanges();
    const button = (fixture.nativeElement as HTMLElement).querySelector('button.open-summary') as HTMLButtonElement;
    const openMenu = () => { button.click(); fixture.detectChanges(); };
    const items = () => Array.from(document.querySelectorAll<HTMLElement>('.open-connections-menu [role="menuitemcheckbox"]'));
    const item = (name: string) => items().find(i => text(i.querySelector('.connection-name')) === name)!;
    return { fixture, button, openMenu, items, item };
  }

  afterEach(() => document.querySelectorAll('.cdk-overlay-container').forEach(overlay => overlay.replaceChildren()));

  it('the button says how many are connected and shown, and reads nothing until it is opened', () => {
    const { button } = render();

    expect(text(button)).toBe('2 connected, 2 shown');
    expect(button.getAttribute('title')).toBe('Connect or disconnect');
    expect(connections.getConnections).not.toHaveBeenCalled();
  });

  it('opened, it lists every stored connection, the connected ones checked, and a way to the Connections screen', () => {
    const { openMenu, items } = render();

    openMenu();

    expect(items().map(i => [text(i.querySelector('.connection-name')), i.getAttribute('aria-checked')])).toStrictEqual([['orders-prod', 'true'], ['orders-dev', 'true'], ['orders-test', 'false']]);
    const manage = document.querySelector('.open-connections-menu a[mat-menu-item]') as HTMLAnchorElement;
    expect([text(manage), manage.getAttribute('href')]).toStrictEqual(['Manage connections', '/connections']);
  });

  it('a click on a connected one disconnects only that one and says so', () => {
    const { openMenu, item } = render();
    openMenu();

    item('orders-dev').click();

    expect(connections.disconnectOne.mock.calls).toStrictEqual([['c2']]);
    expect(connections.connect).not.toHaveBeenCalled();
    expect(snack.open.mock.calls[0][0]).toBe('Disconnected from orders-dev');
  });

  it('a click on one that is not connected connects it, leaving the others, and says so', () => {
    const { openMenu, item } = render();
    openMenu();

    item('orders-test').click();

    expect(connections.connect.mock.calls).toStrictEqual([['c3']]);
    expect(connections.disconnectOne).not.toHaveBeenCalled();
    expect(snack.open.mock.calls[0][0]).toBe('Connected to orders-test');
  });

  it('a connect that fails says why in the app\'s own words, never the text of the broker, and reads the open connections again', () => {
    const { openMenu, item } = render();
    connections.connect.mockReturnValue(throwError(() => ({ status: 502, error: { code: 'broker_unreachable', message: 'SocketException: secret-host refused' } })));
    openMenu();

    item('orders-test').click();

    const said = snack.open.mock.calls[0][0] as string;
    expect(said.startsWith('orders-test was not connected.')).toBe(true);
    expect(said).not.toContain('SocketException');
    expect(connections.refreshOpen).toHaveBeenCalledTimes(1);
  });

  it('a disconnect that fails says so and reads the open connections again', () => {
    const { openMenu, item } = render();
    connections.disconnectOne.mockReturnValue(throwError(() => ({ status: 500 })));
    openMenu();

    item('orders-prod').click();

    expect(snack.open.mock.calls[0][0]).toBe('orders-prod was not disconnected: the local API answered with an error.');
    expect(connections.refreshOpen).toHaveBeenCalledTimes(1);
  });

  it('when the stored connections cannot be read the list says so, and still leads to the Connections screen', () => {
    const { openMenu, items } = render();
    connections.getConnections.mockReturnValue(throwError(() => ({ status: 500 })));

    openMenu();

    expect(items()).toHaveLength(0);
    expect(text(document.querySelector('.open-connections-menu [role="alert"]'))).toBe('Could not read the saved connections.');
    expect(document.querySelector('.open-connections-menu a[mat-menu-item]')).not.toBeNull();
  });
});
