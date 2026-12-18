import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError, call, type Schemas } from '../../api/client'
import { keys as workspaceKeys } from '../workspaces/queries'

export type Invitation = Schemas['Invitation']
export type CreatedInvitation = Schemas['CreatedInvitation']
export type InvitationPreview = Schemas['InvitationPreview']

export const INVITATION_REFRESH_MS = 10_000

export const invitationKeys = {
  // po ['ws', id], kad išsivalytų perjungiant workspace
  forWorkspace: (workspaceId: string) => ['ws', workspaceId, 'invitations'] as const,
  mine: ['invitations', 'mine'] as const,
  preview: (token: string) => ['invitations', 'preview', token] as const,
}

export function useWorkspaceInvitations(workspaceId: string) {
  return useQuery({
    queryKey: invitationKeys.forWorkspace(workspaceId),
    queryFn: () =>
      call(
        api.GET('/workspaces/{workspaceId}/invitations', {
          params: { path: { workspaceId }, query: { limit: 100 } },
        }),
      ),
    select: (page) => page.items,
  })
}

export function useCreateInvitation(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (email: string) =>
      call(api.POST('/workspaces/{workspaceId}/invitations', { params: { path: { workspaceId } }, body: { email } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: invitationKeys.forWorkspace(workspaceId) }),
  })
}

export function useRevokeInvitation(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (invitationId: string) =>
      call(
        api.DELETE('/workspaces/{workspaceId}/invitations/{invitationId}', {
          params: { path: { workspaceId, invitationId } },
        }),
      ),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: invitationKeys.forWorkspace(workspaceId) }),
  })
}

export function useMyInvitations() {
  return useQuery({
    queryKey: invitationKeys.mine,
    queryFn: () => call(api.GET('/invitations', { params: { query: { limit: 100 } } })),
    refetchInterval: INVITATION_REFRESH_MS,
    refetchOnWindowFocus: 'always',
    select: (page) => page.items,
  })
}

export function useInvitationPreview(token: string) {
  return useQuery({
    queryKey: invitationKeys.preview(token),
    queryFn: () => call(api.GET('/invitations/{token}', { params: { path: { token } } })),
    retry: false,
  })
}

type JoinArgs = { workspaceId: string } & ({ invitationToken: string } | { invitationId: string })

export function useJoinWorkspace() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ workspaceId, ...body }: JoinArgs) =>
      call(api.POST('/workspaces/{workspaceId}/members', { params: { path: { workspaceId } }, body })),
    // ką tik užsiregistravus workspace servisas gali dar nežinoti profilio ir grąžina 503
    retry: (count, error) => count < 3 && error instanceof ApiError && error.status === 503,
    retryDelay: (_, error) => ((error instanceof ApiError && error.retryAfterSeconds) || 1) * 1000,
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: workspaceKeys.myWorkspaces }),
        queryClient.invalidateQueries({ queryKey: invitationKeys.mine }),
      ]),
  })
}

export function invitationProblem(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return undefined
  switch (error.code) {
    case 'INVITATION_USED':
      return 'This invitation has already been used.'
    case 'INVITATION_EXPIRED':
      return 'This invitation has expired. Ask for a new one.'
    case 'INVITATION_REVOKED':
      return 'This invitation was revoked.'
    case 'NOT_FOUND':
      return 'Invitation not found. Check the link.'
    default:
      return undefined
  }
}
