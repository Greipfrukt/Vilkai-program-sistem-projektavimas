import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, call, type Schemas } from '../../api/client'

export type Channel = Schemas['Channel']
export type ChannelVisibility = Schemas['ChannelVisibility']

export const LIMITS = { channelNameMin: 2, channelNameMax: 50, searchMax: 100 } as const

// Visi raktai po ['ws', workspaceId] – išvalomi perjungiant workspace (žr. forgetOtherWorkspaces).
export const channelKeys = {
  all: (workspaceId: string) => ['ws', workspaceId, 'channels'] as const,
  joined: (workspaceId: string) => ['ws', workspaceId, 'channels', 'joined'] as const,
  catalog: (workspaceId: string, q: string) => ['ws', workspaceId, 'channels', 'catalog', q] as const,
  detail: (workspaceId: string, channelId: string) => ['ws', workspaceId, 'channels', 'detail', channelId] as const,
}

/** Šoniniam meniu: kanalai, kuriuose dalyvauju (be archyvuotų). */
export function useJoinedChannels(workspaceId: string) {
  return useQuery({
    queryKey: channelKeys.joined(workspaceId),
    queryFn: () =>
      call(
        api.GET('/workspaces/{workspaceId}/channels', {
          params: { path: { workspaceId }, query: { joined: true, archived: false, sort: 'name', limit: 100 } },
        }),
      ),
    select: (page) => page.items,
  })
}

/** Katalogas: vieši kanalai, kuriuose dar nedalyvauju (FR-010). */
export function usePublicChannelCatalog(workspaceId: string, q: string) {
  return useQuery({
    queryKey: channelKeys.catalog(workspaceId, q),
    queryFn: () =>
      call(
        api.GET('/workspaces/{workspaceId}/channels', {
          params: {
            path: { workspaceId },
            query: { visibility: 'PUBLIC', joined: false, archived: false, q: q || undefined, sort: 'name', limit: 100 },
          },
        }),
      ),
    placeholderData: (previous) => previous,
  })
}

export function useChannel(workspaceId: string, channelId: string) {
  const queryClient = useQueryClient()
  return useQuery({
    queryKey: channelKeys.detail(workspaceId, channelId),
    queryFn: () => call(api.GET('/channels/{channelId}', { params: { path: { channelId } } })),
    // Kol kraunasi – iš šoninio meniu sąrašo, jei ten yra.
    placeholderData: () =>
      queryClient
        .getQueryData<Schemas['ChannelPage']>(channelKeys.joined(workspaceId))
        ?.items.find((c) => c.id === channelId),
  })
}

export function useCreateChannel(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: Schemas['CreateChannelRequest']) =>
      call(api.POST('/workspaces/{workspaceId}/channels', { params: { path: { workspaceId } }, body })),
    onSuccess: (channel) => {
      queryClient.setQueryData(channelKeys.detail(workspaceId, channel.id), channel)
      return queryClient.invalidateQueries({ queryKey: channelKeys.all(workspaceId) })
    },
  })
}

/** Prisijungti prie viešo kanalo: POST participants su savo userId (200 – jau dalyvauja, 201 – pridėtas). */
export function useJoinChannel(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ channelId, userId }: { channelId: string; userId: string }) =>
      call(api.POST('/channels/{channelId}/participants', { params: { path: { channelId } }, body: { userId } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: channelKeys.all(workspaceId) }),
  })
}

export type Participant = Schemas['Participant']

const participantsKey = (workspaceId: string, channelId: string) =>
  ['ws', workspaceId, 'channels', 'participants', channelId] as const

export function useUpdateChannel(workspaceId: string, channelId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: Schemas['UpdateChannelRequest']) =>
      call(api.PATCH('/channels/{channelId}', { params: { path: { channelId } }, body })),
    onSuccess: (channel) => {
      queryClient.setQueryData(channelKeys.detail(workspaceId, channelId), channel)
      return queryClient.invalidateQueries({ queryKey: channelKeys.all(workspaceId) })
    },
  })
}

export function useChannelParticipants(workspaceId: string, channelId: string) {
  return useQuery({
    queryKey: participantsKey(workspaceId, channelId),
    queryFn: () =>
      call(
        api.GET('/channels/{channelId}/participants', {
          params: { path: { channelId }, query: { limit: 100 } },
        }),
      ),
  })
}

// jei userId = mano id, tai išėjimas iš kanalo
export function useRemoveParticipant(workspaceId: string, channelId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (userId: string) =>
      call(api.DELETE('/channels/{channelId}/participants/{userId}', { params: { path: { channelId, userId } } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: channelKeys.all(workspaceId) }),
  })
}
