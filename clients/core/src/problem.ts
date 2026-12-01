import { ConfirmationNeeded, ProblemDetails } from './models';

/** A response other than 2xx from the endpoints, with the RFC 9457 problem body when there is one. */
export class PushApiError extends Error {
  /** HTTP status; 0 when the request never got an answer (network error). */
  readonly status: number;
  /** The parsed body (a problem details object for the endpoints' errors), or the text, or null. */
  readonly body: unknown;

  constructor(status: number, body: unknown, message?: string) {
    super(message ?? `Push campaigns request failed (${status || 'network error'}).`);
    this.name = 'PushApiError';
    this.status = status;
    this.body = body;
  }

  /** The body as problem details (empty when it is not an object). */
  get problem(): ProblemDetails {
    return typeof this.body === 'object' && this.body ? (this.body as ProblemDetails) : {};
  }
}

/** Messages from an RFC 9457 problem body: field errors first, then detail or title. */
export function problemMessagesFromBody(body: unknown): string[] {
  const problem = (typeof body === 'object' && body ? body : {}) as ProblemDetails;
  const messages: string[] = [];
  for (const fieldMessages of Object.values(problem.errors ?? {})) {
    for (const message of fieldMessages ?? []) if (message && !messages.includes(message)) messages.push(message);
  }
  if (!messages.length) {
    const text = problem.detail || problem.title;
    if (text) messages.push(text);
  }
  return messages;
}

/** The numbers of a 409 that asks to confirm a large audience (`POST /campaigns/{id}/schedule`), else null. */
export function confirmationNeededFromBody(status: number, body: unknown): ConfirmationNeeded | null {
  if (status !== 409) return null;
  const fields = (typeof body === 'object' && body ? body : {}) as Partial<ConfirmationNeeded>;
  if (fields.confirmationNeeded !== true) return null;
  return { confirmationNeeded: true, people: Number(fields.people) || 0, devices: Number(fields.devices) || 0 };
}

/** Messages of a failed call ({@link PushApiError}); empty for anything else. */
export function problemMessages(error: unknown): string[] {
  return error instanceof PushApiError ? problemMessagesFromBody(error.body) : [];
}

/** The large-audience confirmation a failed schedule asks for, else null. */
export function confirmationNeeded(error: unknown): ConfirmationNeeded | null {
  return error instanceof PushApiError ? confirmationNeededFromBody(error.status, error.body) : null;
}

export function isConflict(error: unknown): boolean {
  return error instanceof PushApiError && error.status === 409;
}

/** Whether a call was stopped by its abort signal (not a failure to show). */
export function isAbortError(error: unknown): boolean {
  return typeof error === 'object' && !!error && (error as { name?: string }).name === 'AbortError';
}
