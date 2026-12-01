import { useCallback, useMemo, useRef, useState, type ReactNode } from 'react'
import { ApiError, errorMessage } from '../api/client'
import { ToastContext, type ToastApi, type ToastInput } from './toastContext'

type Toast = Required<Pick<ToastInput, 'kind' | 'message'>> & { id: number; meta?: string }

const TIMEOUT_MS = 6000

/** Trumpi pranešimai apatiniame dešiniajame kampe. Ekrano skaitytuvai juos perskaito (aria-live). */
export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([])
  const nextId = useRef(1)

  const dismiss = useCallback((id: number) => {
    setToasts((list) => list.filter((t) => t.id !== id))
  }, [])

  const show = useCallback(
    ({ kind = 'info', message, meta }: ToastInput) => {
      const id = nextId.current++
      setToasts((list) => [...list.slice(-3), { id, kind, message, meta }])
      window.setTimeout(() => dismiss(id), TIMEOUT_MS)
    },
    [dismiss],
  )

  const api = useMemo<ToastApi>(
    () => ({
      show,
      error: (error: unknown) =>
        show({
          kind: 'error',
          message: errorMessage(error),
          meta: error instanceof ApiError && error.correlationId ? `Error ID: ${error.correlationId}` : undefined,
        }),
    }),
    [show],
  )

  return (
    <ToastContext.Provider value={api}>
      {children}
      <div className="toasts" aria-live="polite">
        {toasts.map((toast) => (
          <div key={toast.id} className={`toast toast--${toast.kind}`} role={toast.kind === 'error' ? 'alert' : 'status'}>
            <span className="toast__text">
              {toast.message}
              {toast.meta && <span className="toast__meta">{toast.meta}</span>}
            </span>
            <button type="button" className="icon-btn" aria-label="Dismiss" onClick={() => dismiss(toast.id)}>
              ×
            </button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  )
}
