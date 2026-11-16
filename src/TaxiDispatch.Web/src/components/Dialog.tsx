import { useEffect, useRef, type ReactNode } from "react";

interface Props {
  children: ReactNode;
  /** Called on a backdrop click; leave out to keep the dialog open (e.g. a half-typed order). */
  onBackdrop?: () => void;
  label: string;
  /** Two-column order form (map left, fields right). */
  wide?: boolean;
}

/**
 * Dialog over the call center board (new order, ride details). Focus moves into it when it opens and back to where it
 * was when it closes; the page behind doesn't scroll. Esc is handled by the call center (picking first, then closing).
 */
export function Dialog({ children, onBackdrop, label, wide }: Props) {
  const box = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const before = document.activeElement as HTMLElement | null;
    // the form's own autoFocus field wins; otherwise focus the box itself
    if (box.current && !box.current.contains(document.activeElement)) box.current.focus();
    const overflow = document.body.style.overflow;
    document.body.style.overflow = "hidden";
    return () => {
      document.body.style.overflow = overflow;
      before?.focus?.();
    };
  }, []);

  return (
    <div className="dialog-backdrop" onMouseDown={e => { if (e.target === e.currentTarget) onBackdrop?.(); }}>
      <div className={`dialog-box${wide ? " wide" : ""}`} role="dialog" aria-modal="true" aria-label={label} tabIndex={-1} ref={box}>
        {children}
      </div>
    </div>
  );
}
