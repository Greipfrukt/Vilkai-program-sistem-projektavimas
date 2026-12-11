import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { api, call, type Schemas } from '../../api/client'
import type { AssignableRole } from './memberPermissions'

export type Workspace = Schemas['Workspace']
export type WorkspaceRole = Schemas['WorkspaceRole']
export type Member = Schemas['Member']

/**
 * Query raktai.
 * Visi su konkrečiu workspace susiję duomenys prasideda ['ws', workspaceId, ...] –
 * taip perjungiant workspace galima vienu kartu išmesti kito workspace duomenis (A-03).
 */
export const keys = {
  myWorkspaces: ['workspaces', 'mine'] as const,
  workspace: (workspaceId: string) => ['ws', workspaceId, 'detail'] as const,
  allMembers: (workspaceId: string) => ['ws', workspaceId, 'members'] as const,
  members: (workspaceId: string, params: MemberQuery) => ['ws', workspaceId, 'members', params] as const,
}

export const LIMITS = { workspaceNameMin: 2, workspaceNameMax: 64 } as const

export function useMyWorkspaces() {
  return useQuery({
    queryKey: keys.myWorkspaces,
    queryFn: () => call(api.GET('/workspaces', { params: { query: { limit: 100, sort: 'name' } } })),
    select: (page) => page.items,
  })
}

export function useWorkspace(workspaceId: string) {
  const queryClient = useQueryClient()
  return useQuery({
    queryKey: keys.workspace(workspaceId),
    queryFn: () => call(api.GET('/workspaces/{workspaceId}', { params: { path: { workspaceId } } })),
    // Kol kraunasi, rodome tai, ką jau žinome iš sąrašo.
    placeholderData: () =>
      queryClient
        .getQueryData<Schemas['WorkspacePage']>(keys.myWorkspaces)
        ?.items.find((w) => w.id === workspaceId),
  })
}

export function useCreateWorkspace() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (name: string) => call(api.POST('/workspaces', { body: { name } })),
    onSuccess: (workspace) => {
      queryClient.setQueryData(keys.workspace(workspace.id), workspace)
      return queryClient.invalidateQueries({ queryKey: keys.myWorkspaces })
    },
  })
}

/** Išmeta visų kitų workspace duomenis iš cache – kad nesimatytų svetimi kanalai ar nariai. */
export function forgetOtherWorkspaces(queryClient: QueryClient, currentWorkspaceId: string) {
  queryClient.removeQueries({
    predicate: (query) => query.queryKey[0] === 'ws' && query.queryKey[1] !== currentWorkspaceId,
  })
}

export type MemberSort = 'displayName' | '-joinedAtUtc' | 'joinedAtUtc'

export type MemberQuery = {
  q?: string
  role?: WorkspaceRole
  sort: MemberSort
  offset: number
  limit: number
}

export function useMembers(workspaceId: string, params: MemberQuery) {
  return useQuery({
    queryKey: keys.members(workspaceId, params),
    queryFn: () =>
      call(
        api.GET('/workspaces/{workspaceId}/members', {
          params: { path: { workspaceId }, query: { ...params, q: params.q || undefined } },
        }),
      ),
    // Keičiant filtrą senas sąrašas lieka matomas, kol ateina naujas.
    placeholderData: (previous) => previous,
  })
}

export function refreshMembership(queryClient: QueryClient, workspaceId: string) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: keys.allMembers(workspaceId) }),
    queryClient.invalidateQueries({ queryKey: keys.workspace(workspaceId) }),
    queryClient.invalidateQueries({ queryKey: keys.myWorkspaces }),
  ])
}

export function dropLeftWorkspace(queryClient: QueryClient, workspaceId: string) {
  queryClient.setQueryData<Schemas['WorkspacePage']>(keys.myWorkspaces, (page) => {
    if (!page?.items.some((w) => w.id === workspaceId)) return page
    return { ...page, total: Math.max(0, page.total - 1), items: page.items.filter((w) => w.id !== workspaceId) }
  })
}

export function useChangeMemberRole(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ userId, role }: { userId: string; role: AssignableRole }) =>
      call(
        api.PATCH('/workspaces/{workspaceId}/members/{userId}', {
          params: { path: { workspaceId, userId } },
          body: { role },
        }),
      ),
    onSettled: () => refreshMembership(queryClient, workspaceId),
  })
}

export function useRemoveMember(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (userId: string) =>
      call(
        api.DELETE('/workspaces/{workspaceId}/members/{userId}', { params: { path: { workspaceId, userId } } }),
      ),
    onSettled: () =>
      Promise.all([
        refreshMembership(queryClient, workspaceId),
        queryClient.invalidateQueries({ queryKey: ['ws', workspaceId, 'channels'] }),
      ]),
  })
}

export function useLeaveWorkspace(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (myUserId: string) =>
      call(
        api.DELETE('/workspaces/{workspaceId}/members/{userId}', {
          params: { path: { workspaceId, userId: myUserId } },
        }),
      ),
    onSuccess: async () => {
      await queryClient.cancelQueries({ queryKey: keys.myWorkspaces })
      dropLeftWorkspace(queryClient, workspaceId)
    },
    onError: () => refreshMembership(queryClient, workspaceId),
  })
}

export function useTransferOwnership(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (newOwnerUserId: string) =>
      call(
        api.POST('/workspaces/{workspaceId}/ownership-transfers', {
          params: { path: { workspaceId } },
          body: { newOwnerUserId },
        }),
      ),
    onSuccess: (workspace) => queryClient.setQueryData(keys.workspace(workspaceId), workspace),
    onSettled: () => refreshMembership(queryClient, workspaceId),
  })
}

export const ROLE_LABEL: Record<WorkspaceRole, string> = {
  OWNER: 'Owner',
  ADMINISTRATOR: 'Admin',
  MEMBER: 'Member',
}

export function canManageWorkspace(role: WorkspaceRole | undefined): boolean {
  return role === 'OWNER' || role === 'ADMINISTRATOR'
}
