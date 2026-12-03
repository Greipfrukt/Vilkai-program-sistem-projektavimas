import type { Schemas } from '../api/client'

type Frame<T extends string, P> = {
  type: T
  payload: P
  id?: string
  sentAtUtc?: string
}

export type ServerFrame =
  | Frame<'session.ready', Schemas['WsSessionReady']>
  | Frame<'workspace.selected', Schemas['WsWorkspaceSelect']>
  | Frame<'heartbeat.ack', Schemas['WsHeartbeatAck']>
  | Frame<'message.created', Schemas['Message']>
  | Frame<'message.updated', Schemas['Message']>
  | Frame<'message.deleted', Schemas['WsMessageDeleted']>
  | Frame<'reaction.changed', Schemas['WsReactionChanged']>
  | Frame<'read-cursor.updated', Schemas['ReadState']>
  | Frame<'conversation.created', Schemas['Conversation']>
  | Frame<'channel.updated', Schemas['WsChannelUpdated']>
  | Frame<'presence.changed', Schemas['Presence']>
  | Frame<'notification.created', Schemas['Notification']>
  | Frame<'access.revoked', Schemas['WsAccessRevoked']>
  | Frame<'resync.required', Schemas['WsResyncRequired']>
  | Frame<'error', Schemas['WsError']>

export type ClientFrame =
  | Frame<'workspace.select', Schemas['WsWorkspaceSelect']>
  | Frame<'heartbeat', Record<string, never>>

export type ServerFrameType = ServerFrame['type']

export type ServerPayload<T extends ServerFrameType> = Extract<ServerFrame, { type: T }>['payload']

export function parseServerFrame(data: string): ServerFrame | null {
  try {
    const frame = JSON.parse(data)
    if (typeof frame?.type !== 'string' || typeof frame.payload !== 'object' || frame.payload === null) {
      return null
    }
    return frame as ServerFrame
  } catch {
    return null
  }
}
