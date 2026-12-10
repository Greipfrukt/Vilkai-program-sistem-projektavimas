import type { Message } from './history'

export type ConversationRights = { canWrite: boolean; canModerate: boolean }

export type MessagePermissions = {
  canEdit: boolean
  deleteAs: 'AUTHOR' | 'MODERATOR' | null
}

export function messagePermissions(message: Message, myUserId: string, rights: ConversationRights): MessagePermissions {
  if (message.deleted || message.kind !== 'USER') {
    return { canEdit: false, deleteAs: null }
  }
  if (message.sender.userId === myUserId) {
    return { canEdit: rights.canWrite, deleteAs: rights.canWrite ? 'AUTHOR' : null }
  }
  return { canEdit: false, deleteAs: rights.canModerate ? 'MODERATOR' : null }
}
