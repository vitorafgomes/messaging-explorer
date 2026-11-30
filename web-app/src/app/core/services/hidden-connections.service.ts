import { Injectable, signal } from '@angular/core';

const KEY = 'entities-hidden-connections';

/**
 * The open connections whose entities the user hid on Entities, remembered on this computer by the id of the stored
 * connection. Hiding closes nothing: the connection stays open and Monitoring keeps reading it.
 */
@Injectable({ providedIn: 'root' })
export class HiddenConnectionsService {
  private readonly ids = signal<ReadonlySet<string>>(read());

  isHidden(connectionId: string): boolean {
    return this.ids().has(connectionId);
  }

  /** Hides the entities of a connection that shows them, and shows those of one that hides them. */
  toggle(connectionId: string): void {
    const next = new Set(this.ids());
    if (!next.delete(connectionId)) next.add(connectionId);
    this.ids.set(next);
    try {
      localStorage.setItem(KEY, JSON.stringify([...next]));
    } catch {
      return;
    }
  }
}

function read(): ReadonlySet<string> {
  try {
    const stored: unknown = JSON.parse(localStorage.getItem(KEY) ?? '[]');
    return new Set(Array.isArray(stored) ? stored.filter((id): id is string => typeof id === 'string') : []);
  } catch {
    return new Set();
  }
}
