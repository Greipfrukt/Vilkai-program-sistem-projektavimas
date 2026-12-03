export const CloseCode = {
  Normal: 1000,
  GoingAway: 1001,
  Abnormal: 1006,
  ServiceRestart: 1012,
  SessionInvalid: 4001,
  WorkspaceAccessRevoked: 4003,
  HeartbeatTimeout: 4008,
  RateLimited: 4029,
} as const

export const RATE_LIMIT_RECONNECT_MS = 10_000

export type CloseAction =
  | { kind: 'stop' }
  | { kind: 'reconnect-now' }
  | { kind: 'reconnect-after'; ms: number }
  | { kind: 'backoff' }
  | { kind: 'sign-in' }
  | { kind: 'select-workspace' }

export function closeAction(code: number): CloseAction {
  switch (code) {
    case CloseCode.Normal:
      return { kind: 'stop' }
    case CloseCode.GoingAway:
    case CloseCode.ServiceRestart:
      return { kind: 'reconnect-now' }
    case CloseCode.SessionInvalid:
      return { kind: 'sign-in' }
    case CloseCode.WorkspaceAccessRevoked:
      return { kind: 'select-workspace' }
    case CloseCode.RateLimited:
      return { kind: 'reconnect-after', ms: RATE_LIMIT_RECONNECT_MS }
    case CloseCode.HeartbeatTimeout:
    default:
      return { kind: 'backoff' }
  }
}
