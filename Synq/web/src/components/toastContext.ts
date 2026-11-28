import { createContext, useContext } from 'react'

export type ToastKind = 'info' | 'success' | 'error'

export type ToastInput = {
  kind?: ToastKind
  message: string
  /** Pvz. klaidos correlationId – padeda rasti įrašą loguose. */
  meta?: string
}

export type ToastApi = {
  show: (toast: ToastInput) => void
  error: (error: unknown) => void
}

export const ToastContext = createContext<ToastApi | null>(null)

export function useToast(): ToastApi {
  const ctx = useContext(ToastContext)
  if (!ctx) throw new Error('useToast must be used inside <ToastProvider>')
  return ctx
}
