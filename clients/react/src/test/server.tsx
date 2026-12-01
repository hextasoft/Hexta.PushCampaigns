import type { PushConfirmRequest } from '@hexta/push-campaigns-core';
import { render, type RenderResult } from '@testing-library/react';
import type { ReactElement } from 'react';
import { PushCampaignsProvider, type PushCampaignsProviderProps } from '../provider';
import { sampleConfig } from './fixtures';

export interface RecordedCall {
  method: string;
  /** Path and query under the base, e.g. `/campaigns?page=1&pageSize=20`. */
  path: string;
  body: unknown;
  headers: Record<string, string>;
}

type Answer = unknown | ((call: RecordedCall) => unknown);

/** A reply with a status other than 200 (a problem body for errors). */
export class Reply {
  constructor(
    readonly status: number,
    readonly body: unknown = null,
    readonly contentType = 'application/json',
  ) {}
}

/**
 * A pretend server for the pages: routes are `"METHOD /path"` (the path without the query, or with it for an exact
 * match), answered with a value, a {@link Reply} or a function. Unknown routes answer 404. Every call is recorded.
 */
export class FakeServer {
  readonly calls: RecordedCall[] = [];
  private readonly routes = new Map<string, Answer[]>();

  constructor(readonly base = '/api/push') {}

  /** Answers every call to the route with `answer` (or each answer in turn, the last one repeating). */
  on(route: string, ...answers: Answer[]): this {
    this.routes.set(route, answers);
    return this;
  }

  /** Calls to a route (`"POST /campaigns"`), path without the query. */
  callsTo(route: string): RecordedCall[] {
    const [method, path] = route.split(' ');
    return this.calls.filter((call) => call.method === method && call.path.split('?')[0] === path);
  }

  readonly fetch = (async (input: RequestInfo | URL, init: RequestInit = {}): Promise<Response> => {
    const url = String(input);
    const path = url.startsWith(this.base) ? url.slice(this.base.length) : url;
    const method = (init.method ?? 'GET').toUpperCase();
    const raw = init.body;
    const call: RecordedCall = {
      method,
      path,
      body: typeof raw === 'string' ? JSON.parse(raw) : raw,
      headers: (init.headers ?? {}) as Record<string, string>,
    };
    this.calls.push(call);
    const answers = this.routes.get(`${method} ${path}`) ?? this.routes.get(`${method} ${path.split('?')[0]}`);
    if (!answers) return new Response(JSON.stringify({ title: 'Not found' }), { status: 404, headers: { 'Content-Type': 'application/json' } });
    const next = answers.length > 1 ? answers.shift() : answers[0];
    const value = typeof next === 'function' ? (next as (call: RecordedCall) => unknown)(call) : next;
    const resolved = await value;
    if (init.signal?.aborted) throw new DOMException('Aborted', 'AbortError');
    if (resolved instanceof Reply) {
      const text = resolved.body === null ? null : resolved.contentType.includes('json') ? JSON.stringify(resolved.body) : String(resolved.body);
      return new Response(text, { status: resolved.status, headers: { 'Content-Type': resolved.contentType } });
    }
    if (resolved === undefined) return new Response(null, { status: 204 });
    return new Response(JSON.stringify(resolved), { status: 200, headers: { 'Content-Type': 'application/json' } });
  }) as typeof fetch;
}

/** A server with the sample configuration, no festivals and an audience of 1,200. */
export function standardServer(): FakeServer {
  return new FakeServer()
    .on('GET /config', sampleConfig())
    .on('GET /festivals', [])
    .on('POST /audience/count', { people: 1200, devices: 1500, skippedOptedOut: 40, skippedCap: 12 });
}

export interface Rendered extends RenderResult {
  server: FakeServer;
  asked: PushConfirmRequest[];
  /** What the next confirmations answer. */
  answers: { next: boolean };
}

/** Renders `ui` inside a provider talking to `server`, with confirmations answered by `answers.next`. */
export function renderWithPush(
  ui: ReactElement,
  server: FakeServer = standardServer(),
  props: Partial<PushCampaignsProviderProps> = {},
): Rendered {
  const asked: PushConfirmRequest[] = [];
  const answers = { next: true };
  const result = render(
    <PushCampaignsProvider
      apiBaseUrl={server.base}
      sender="platform"
      fetch={server.fetch}
      audienceCountDebounceMs={0}
      confirm={async (request) => {
        asked.push(request);
        return answers.next;
      }}
      {...props}
    >
      {ui}
    </PushCampaignsProvider>,
  );
  return { ...result, server, asked, answers };
}
