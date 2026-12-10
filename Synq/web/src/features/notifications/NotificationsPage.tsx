import { useMemo, useState } from 'react'
import { useNavigate, useOutletContext } from 'react-router-dom'
import { errorMessage } from '../../api/client'
import { Avatar } from '../../components/Avatar'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { SegmentedControl } from '../../components/SegmentedControl'
import { LoadingScreen } from '../../components/Spinner'
import { Page } from '../../layout/AppLayout'
import { useJoinedChannels } from '../channels/queries'
import type { WorkspaceOutletContext } from '../workspaces/WorkspaceLayout'
import {
  formatNotificationTime,
  notificationPath,
  notificationText,
  unreadTotal,
  type Notification,
  type NotificationFilter,
} from './notifications'
import { useMarkAllNotificationsRead, useMarkNotificationRead, useNotifications } from './queries'
import './notifications.css'

const FILTER_OPTIONS: { value: NotificationFilter; label: string }[] = [
  { value: 'unread', label: 'Unread' },
  { value: 'all', label: 'All' },
]

export function NotificationsPage() {
  const { workspace } = useOutletContext<WorkspaceOutletContext>()
  const navigate = useNavigate()
  const [filter, setFilter] = useState<NotificationFilter>('unread')
  const { data, error, isPending, refetch, hasNextPage, fetchNextPage, isFetchingNextPage } = useNotifications(
    workspace.id,
    filter,
  )
  const markRead = useMarkNotificationRead(workspace.id)
  const markAllRead = useMarkAllNotificationsRead(workspace.id)
  const { data: channels } = useJoinedChannels(workspace.id)
  const channelIds = useMemo(() => new Set(channels?.map((channel) => channel.id)), [channels])

  const items = data?.pages.flatMap((page) => page.items) ?? []
  const unread = unreadTotal(data)

  function open(notification: Notification) {
    if (!notification.read) markRead.mutate(notification.id)
    navigate(notificationPath(workspace.id, notification, channelIds))
  }

  return (
    <Page
      title="Notifications"
      actions={
        <Button
          variant="secondary"
          size="sm"
          disabled={unread === 0}
          loading={markAllRead.isPending}
          onClick={() => markAllRead.mutate()}
        >
          Mark all as read
        </Button>
      }
    >
      <div className="notifications">
        <SegmentedControl<NotificationFilter> label="Show" value={filter} options={FILTER_OPTIONS} onChange={setFilter} />
        {markAllRead.error && <Alert>{errorMessage(markAllRead.error)}</Alert>}
        {isPending ? (
          <LoadingScreen label="Loading notifications…" />
        ) : error && items.length === 0 ? (
          <EmptyState
            title="Could not load notifications"
            action={
              <Button variant="secondary" onClick={() => void refetch()}>
                Try again
              </Button>
            }
          >
            {errorMessage(error)}
          </EmptyState>
        ) : items.length === 0 ? (
          <EmptyState title={filter === 'unread' ? 'You are all caught up' : 'No notifications yet'}>
            Mentions and direct messages will show up here.
          </EmptyState>
        ) : (
          <>
            <ul className="notification-list">
              {items.map((notification) => (
                <li key={notification.id}>
                  <NotificationRow notification={notification} onOpen={() => open(notification)} />
                </li>
              ))}
            </ul>
            {hasNextPage && (
              <Button
                variant="secondary"
                className="notifications__more"
                loading={isFetchingNextPage}
                onClick={() => void fetchNextPage()}
              >
                Load more
              </Button>
            )}
          </>
        )}
      </div>
    </Page>
  )
}

function NotificationRow({ notification, onOpen }: { notification: Notification; onOpen: () => void }) {
  const className = notification.read ? 'notification' : 'notification notification--unread'
  return (
    <button type="button" className={className} onClick={onOpen}>
      <Avatar name={notification.actor.displayName} colorKey={notification.actor.userId} size={36} />
      <span className="notification__body">
        <span className="notification__head">
          <span className="notification__title">{notificationText(notification)}</span>
          <time className="notification__time" dateTime={notification.createdAtUtc}>
            {formatNotificationTime(notification.createdAtUtc)}
          </time>
        </span>
        <span className="notification__preview">{notification.preview}</span>
      </span>
      {!notification.read && <span className="notification__dot" aria-label="Unread" />}
    </button>
  )
}
