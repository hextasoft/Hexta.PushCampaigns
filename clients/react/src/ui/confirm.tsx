import type { PushConfirmRequest } from '@hexta/push-campaigns-core';
import { useEffect, useId, useRef } from 'react';

/**
 * The built-in confirmation: a native modal `<dialog>` (the browser traps focus; Esc cancels). The confirm button has
 * focus first, except for dangerous actions, where the safe choice has it. Focus goes back where it was afterwards.
 */
export function ConfirmDialog({
  request,
  onAnswer,
}: {
  request: PushConfirmRequest;
  onAnswer: (confirmed: boolean) => void;
}) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const confirmRef = useRef<HTMLButtonElement>(null);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const answerRef = useRef(onAnswer);
  answerRef.current = onAnswer;
  const id = useId();

  useEffect(() => {
    const dialog = dialogRef.current!;
    const previousFocus = document.activeElement as HTMLElement | null;
    if (typeof dialog.showModal === 'function' && !dialog.open) {
      try {
        dialog.showModal();
      } catch {
        dialog.setAttribute('open', '');
      }
    } else if (!dialog.open) {
      dialog.setAttribute('open', '');
    }
    (request.tone === 'danger' ? cancelRef : confirmRef).current?.focus();
    const onCancel = (event: Event) => {
      event.preventDefault();
      answerRef.current(false);
    };
    const onKey = (event: KeyboardEvent) => {
      // Browsers without showModal: Esc still cancels.
      if (event.key === 'Escape') onCancel(event);
    };
    dialog.addEventListener('cancel', onCancel);
    dialog.addEventListener('keydown', onKey);
    return () => {
      dialog.removeEventListener('cancel', onCancel);
      dialog.removeEventListener('keydown', onKey);
      if (dialog.open && typeof dialog.close === 'function') dialog.close();
      previousFocus?.focus?.();
    };
    // Opened once per request.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [request]);

  return (
    <dialog
      ref={dialogRef}
      className="hpc hpc-dialog"
      aria-labelledby={`${id}-title`}
      aria-describedby={`${id}-message`}
    >
      <h2 id={`${id}-title`}>{request.title}</h2>
      <p id={`${id}-message`}>{request.message}</p>
      <div className="hpc-dialog__actions">
        <button ref={cancelRef} type="button" className="hpc-btn" onClick={() => onAnswer(false)}>
          {request.cancelLabel}
        </button>
        <button
          ref={confirmRef}
          type="button"
          className={`hpc-btn ${request.tone === 'danger' ? 'hpc-btn--danger' : 'hpc-btn--primary'}`}
          onClick={() => onAnswer(true)}
        >
          {request.confirmLabel}
        </button>
      </div>
    </dialog>
  );
}
