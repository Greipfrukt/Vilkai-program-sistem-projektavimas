import type { Schemas } from '../../api/client'

type Channel = Schemas['Channel']

export function applyChannelUpdate(
  channel: Channel | undefined,
  update: Schemas['WsChannelUpdated'],
): Channel | undefined {
  if (!channel || channel.id !== update.channelId) {
    return channel
  }
  return {
    ...channel,
    name: update.name,
    archived: update.archived,
    myAccess: update.archived ? { ...channel.myAccess, canWrite: false } : channel.myAccess,
  }
}
