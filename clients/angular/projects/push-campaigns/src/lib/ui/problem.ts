import { HttpErrorResponse } from '@angular/common/http';
import { ConfirmationNeeded, ProblemDetails } from '../models';

/** Messages from an RFC 9457 problem response: field errors first, then detail or title. */
export function problemMessages(error: unknown): string[] {
  if (!(error instanceof HttpErrorResponse)) return [];
  const problem = (typeof error.error === 'object' && error.error ? error.error : {}) as ProblemDetails;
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

/** The numbers of a 409 from `POST /campaigns/{id}/schedule` that asks to confirm a large audience, else null. */
export function confirmationNeeded(error: unknown): ConfirmationNeeded | null {
  if (!(error instanceof HttpErrorResponse) || error.status !== 409) return null;
  const body = (typeof error.error === 'object' && error.error ? error.error : {}) as Partial<ConfirmationNeeded>;
  if (body.confirmationNeeded !== true) return null;
  return { confirmationNeeded: true, people: Number(body.people) || 0, devices: Number(body.devices) || 0 };
}

export function isConflict(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status === 409;
}
