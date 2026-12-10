import type { Schemas } from '../../api/client'
import type { Message } from './history'

export type Conversation = Schemas['Conversation']
export type ConversationPage = Schemas['ConversationPage']
export type ReadState = Schemas['ReadState']

let activeConversationId: string | null = null

export function setActiveConversation(conversationId: string | null) {
  activeConversationId = conversationId
}

export function activeConversation(): string | null {
  return activeConversationId
}

export function hasConversation(page: ConversationPage | undefined, conversationId: string): boolean {
  return page?.items.some((c) => c.id === conversationId) ?? false
}

export function applyNewMessage(
  page: ConversationPage | undefined,
  message: Message,
  myUserId: string,
  isOpen: boolean,
): ConversationPage | undefined {
  if (!page) {
    return page
  }
  const index = page.items.findIndex((c) => c.id === message.conversationId)
  if (index === -1) {
    return page
  }
  const current = page.items[index]
  if (message.seq <= current.latestSeq) {
    return page
  }
  const counts = message.sender.userId !== myUserId && !isOpen
  const mentioned = counts && (message.mentionedUserIds ?? []).includes(myUserId)
  const updated: Conversation = {
    ...current,
    latestSeq: message.seq,
    lastMessageAtUtc: message.createdAtUtc,
    unreadCount: current.unreadCount + (counts ? 1 : 0),
    mentionCount: current.mentionCount + (mentioned ? 1 : 0),
  }
  const items = [updated, ...page.items.filter((_, i) => i !== index)]
  return { ...page, items }
}

export function applyReadState(page: ConversationPage | undefined, state: ReadState): ConversationPage | undefined {
  if (!page) {
    return page
  }
  let changed = false
  const items = page.items.map((c) => {
    if (c.id !== state.conversationId || state.lastReadSeq < c.lastReadSeq) {
      return c
    }
    changed = true
    const caughtUp = state.lastReadSeq >= Math.max(state.latestSeq, c.latestSeq)
    return {
      ...c,
      lastReadSeq: state.lastReadSeq,
      latestSeq: Math.max(state.latestSeq, c.latestSeq),
      unreadCount: state.unreadCount,
      mentionCount: caughtUp ? 0 : c.mentionCount,
    }
  })
  return changed ? { ...page, items } : page
}

export function unreadBadge(conversation: Conversation | undefined): string | null {
  if (!conversation) {
    return null
  }
  if (conversation.mentionCount > 0) {
    return `@${conversation.mentionCount}`
  }
  if (conversation.unreadCount > 0) {
    return conversation.unreadCount > 99 ? '99+' : String(conversation.unreadCount)
  }
  return null
}

export function readCursorTarget(newestLoadedSeq: number | undefined, conversation: Conversation | undefined): number | null {
  const target = Math.max(newestLoadedSeq ?? 0, conversation?.latestSeq ?? 0)
  const alreadyRead = conversation?.lastReadSeq ?? 0
  return target > alreadyRead ? target : null
}
