import { useInfiniteQuery, useMutation, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { api, call } from '../../api/client'
import {
  insertNotification,
  markAllReadInPages,
  markReadInPages,
  nextNotificationOffset,
  NOTIFICATION_LIMITS,
  type Notification,
  type NotificationFilter,
  type NotificationPages,
} from './notifications'

export const NOTIFICATION_REFRESH_MS = 30_000

export const notificationKeys = {
  all: (workspaceId: string) => ['ws', workspaceId, 'notifications'] as const,
  list: (workspaceId: string, filter: NotificationFilter) => ['ws', workspaceId, 'notifications', filter] as const,
}

export function useNotifications(workspaceId: string, filter: NotificationFilter) {
  return useInfiniteQuery({
    queryKey: notificationKeys.list(workspaceId, filter),
    queryFn: ({ pageParam }) =>
      call(
        api.GET('/notifications', {
          params: {
            query: {
              workspaceId,
              read: filter === 'unread' ? false : undefined,
              offset: pageParam,
              limit: NOTIFICATION_LIMITS.pageSize,
              sort: '-createdAtUtc',
            },
          },
        }),
      ),
    initialPageParam: 0,
    getNextPageParam: nextNotificationOffset,
    refetchInterval: NOTIFICATION_REFRESH_MS,
  })
}

function updateNotificationLists(
  queryClient: QueryClient,
  workspaceId: string,
  update: (data: NotificationPages) => NotificationPages,
) {
  queryClient.setQueriesData<NotificationPages>({ queryKey: notificationKeys.all(workspaceId) }, (data) =>
    data ? update(data) : data,
  )
}

export function storeNotification(queryClient: QueryClient, notification: Notification) {
  updateNotificationLists(queryClient, notification.workspaceId, (data) => insertNotification(data, notification))
}

export function useMarkNotificationRead(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (notificationId: string) =>
      call(
        api.PATCH('/notifications/{notificationId}', {
          params: { path: { notificationId } },
          body: { read: true },
        }),
      ),
    onMutate: async (notificationId) => {
      await queryClient.cancelQueries({ queryKey: notificationKeys.all(workspaceId) })
      updateNotificationLists(queryClient, workspaceId, (data) => markReadInPages(data, notificationId))
    },
    onError: () => queryClient.invalidateQueries({ queryKey: notificationKeys.all(workspaceId) }),
  })
}

export function useMarkAllNotificationsRead(workspaceId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => call(api.PATCH('/notifications', { body: { read: true, workspaceId } })),
    onMutate: async () => {
      await queryClient.cancelQueries({ queryKey: notificationKeys.all(workspaceId) })
      updateNotificationLists(queryClient, workspaceId, markAllReadInPages)
    },
    onError: () => queryClient.invalidateQueries({ queryKey: notificationKeys.all(workspaceId) }),
  })
}
