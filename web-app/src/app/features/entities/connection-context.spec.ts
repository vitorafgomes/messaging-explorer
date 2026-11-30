import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { ConnectionGroupService, ConnectionService } from '../../core/services';
import { MAT_DIALOG_DATA } from '@angular/material/dialog';
import { connectionContext } from './connection-context';

describe('connectionContext names the active connection and its environment and group', () => {
  const groups = [
    { id: 'g-client', name: 'Contoso', type: 'client' },
    { id: 'g-env', name: 'Production', type: 'environment', parentId: 'g-client', isProduction: true }
  ];

  function read(connectionId: string | null, connections: () => unknown, getGroups: () => unknown = () => of(groups)) {
    TestBed.configureTestingModule({
      providers: [
        { provide: ConnectionService, useValue: { currentTarget: 'ns.example.net', currentConnectionId: connectionId, getConnections: connections } },
        { provide: ConnectionGroupService, useValue: { getGroups } }
      ]
    });
    return TestBed.runInInjectionContext(() => connectionContext())();
  }

  it('a connection in a client and an environment: its name, its target, "client / environment", and the line names the client as the artboard does', () => {
    const context = read('c-1', () => of([{ id: 'c-1', name: 'contoso-prod', clientId: 'g-client', environmentId: 'g-env' }]));

    expect(context).toStrictEqual({
      connection: 'contoso-prod (ns.example.net)', where: 'Contoso (ns.example.net)', environment: 'Contoso / Production',
      mark: { name: 'Production', isProduction: true }
    });
  });

  describe('in a dialog opened for a connection that is not the active one', () => {
    const stored = [
      { id: 'c-1', name: 'contoso-dev' },
      { id: 'c-2', name: 'contoso-prod', clientId: 'g-client', environmentId: 'g-env' }
    ];

    function readFor(named: string, open: () => unknown) {
      TestBed.configureTestingModule({
        providers: [
          { provide: MAT_DIALOG_DATA, useValue: { connectionId: named } },
          { provide: ConnectionService, useValue: { currentTarget: 'dev.example.net', currentConnectionId: 'c-1', getConnections: () => of(stored), getOpenConnections: open } },
          { provide: ConnectionGroupService, useValue: { getGroups: () => of(groups) } }
        ]
      });
      return TestBed.runInInjectionContext(() => connectionContext())();
    }

    it('names the connection of the dialog, its own broker and its own environment, never the active one', () => {
      const context = readFor('c-2', () => of([{ connectionId: 'c-1', target: 'dev.example.net' }, { connectionId: 'c-2', target: 'prod.example.net' }]));

      expect(context).toStrictEqual({
        connection: 'contoso-prod (prod.example.net)', where: 'Contoso (prod.example.net)', environment: 'Contoso / Production',
        mark: { name: 'Production', isProduction: true }
      });
    });

    it('when that connection is no longer open it says so in place of a broker, and still names its environment', () => {
      const context = readFor('c-2', () => of([{ connectionId: 'c-1', target: 'dev.example.net' }]));

      expect(context.connection).toBe('contoso-prod (not connected)');
      expect(context.mark).toStrictEqual({ name: 'Production', isProduction: true });
    });

    it('when the open connections cannot be read, the broker is not guessed from the active one', () => {
      const context = readFor('c-2', () => throwError(() => new HttpErrorResponse({ status: 500 })));

      expect(JSON.stringify(context)).not.toContain('dev.example.net');
      expect(context.environment).toBe('Environment not known');
    });
  });

  it('a connection in no group says so', () => {
    const context = read('c-1', () => of([{ id: 'c-1', name: 'local' }]));

    expect(context).toStrictEqual({ connection: 'local (ns.example.net)', where: 'local (ns.example.net)', environment: 'No environment', mark: { name: null, isProduction: false } });
  });

  it('when the app does not know which stored connection is active, it never guesses the environment', () => {
    const connections = vi.fn(() => of([]));
    const context = read(null, connections);

    expect(context).toStrictEqual({ connection: 'ns.example.net', where: 'ns.example.net', environment: 'Environment not known' });
    expect(connections).not.toHaveBeenCalled();
  });

  it('when reading the connections fails with a 500, the target is still named and the environment is not guessed', () => {
    const context = read('c-1', () => throwError(() => new HttpErrorResponse({ status: 500 })));

    expect(context).toStrictEqual({ connection: 'ns.example.net', where: 'ns.example.net', environment: 'Environment not known' });
  });
});
