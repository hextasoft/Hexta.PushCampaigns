import { HttpErrorResponse } from '@angular/common/http';
import { ProblemDetails } from '../models';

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

export function isConflict(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status === 409;
}
