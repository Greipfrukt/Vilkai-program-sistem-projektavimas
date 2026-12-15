import { useSyncExternalStore } from "react";

/** A notice shown above every page, e.g. "You were removed from <team>" while the user is elsewhere in the app. */
let current: string | null = null;
const listeners = new Set<() => void>();

function emit(next: string | null) {
  current = next;
  listeners.forEach((listener) => listener());
}

export const noticeStore = {
  show: (text: string) => emit(text),
  clear: () => emit(null),
};

export function useNotice(): string | null {
  return useSyncExternalStore(
    (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    () => current,
  );
}
