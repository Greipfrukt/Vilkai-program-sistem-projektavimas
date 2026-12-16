import { useEffect, useRef, type RefObject } from "react";

/** Closes an open popover on Escape or on a click outside all of the given elements. */
export function useDismiss(open: boolean, close: () => void, ...inside: RefObject<HTMLElement | null>[]) {
  const latest = useRef({ close, inside });
  latest.current = { close, inside };
  useEffect(() => {
    if (!open) return;
    const onPointer = (event: PointerEvent) => {
      if (!latest.current.inside.some((ref) => ref.current?.contains(event.target as Node))) latest.current.close();
    };
    const onKey = (event: KeyboardEvent) => event.key === "Escape" && latest.current.close();
    document.addEventListener("pointerdown", onPointer);
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("pointerdown", onPointer);
      document.removeEventListener("keydown", onKey);
    };
  }, [open]);
}
