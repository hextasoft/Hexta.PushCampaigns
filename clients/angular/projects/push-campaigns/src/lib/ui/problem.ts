import { HttpErrorResponse } from '@angular/common/http';
import { confirmationNeededFromBody, problemMessagesFromBody } from '@hexta/push-campaigns-core';
import { ConfirmationNeeded } from '../models';

/** Messages from an RFC 9457 problem response: field errors first, then detail or title. */
export function problemMessages(error: unknown): string[] {
  return error instanceof HttpErrorResponse ? problemMessagesFromBody(error.error) : [];
}

/** The numbers of a 409 from `POST /campaigns/{id}/schedule` that asks to confirm a large audience, else null. */
export function confirmationNeeded(error: unknown): ConfirmationNeeded | null {
  return error instanceof HttpErrorResponse ? confirmationNeededFromBody(error.status, error.error) : null;
}

export function isConflict(error: unknown): boolean {
  return error instanceof HttpErrorResponse && error.status === 409;
}
