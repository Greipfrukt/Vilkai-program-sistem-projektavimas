import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { ApiError, errorMessage } from '../../api/client'
import { Avatar } from '../../components/Avatar'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { Spinner } from '../../components/Spinner'
import { SelectField } from '../../components/TextField'
import { useToast } from '../../components/toastContext'
import { useCurrentUser } from '../auth/authContext'
import { useOnlineUsers } from '../presence/queries'
import { useMembers } from '../workspaces/queries'
import { useChannelParticipants, useJoinChannel, useRemoveParticipant, type Channel } from './queries'

// privačiam kanale owner/admin gali pridėt ir išmest, išeit gali bet kas
export function ParticipantsPanel({ workspaceId, channel }: { workspaceId: string; channel: Channel }) {
  const me = useCurrentUser()
  const { data, error, isPending } = useChannelParticipants(workspaceId, channel.id)
  const online = useOnlineUsers(workspaceId)
  const remove = useRemoveParticipant(workspaceId, channel.id)
  const toast = useToast()
  const navigate = useNavigate()

  const managesPrivate = channel.visibility === 'PRIVATE' && channel.myAccess.canManage

  function onRemove(userId: string, displayName: string) {
    const leaving = userId === me.id
    remove.mutate(userId, {
      onSuccess: () => {
        toast.show({ kind: 'success', message: leaving ? `You left #${channel.name}.` : `${displayName} removed.` })
        // iš privataus kanalo išėjus jo nebematysim
        if (leaving && channel.visibility === 'PRIVATE') navigate(`/w/${workspaceId}`, { replace: true })
      },
      onError: (e) => toast.error(e),
    })
  }

  return (
    <section className="participants" aria-label="Participants">
      {isPending && <Spinner label="Loading participants" />}
      {error && <Alert>{errorMessage(error)}</Alert>}

      {managesPrivate && !channel.archived && data && (
        <AddParticipant workspaceId={workspaceId} channel={channel} participantIds={data.items.map((p) => p.userId)} />
      )}

      {data && (
        <ul className="participant-list">
          {data.items.map((p) => {
            const isMe = p.userId === me.id
            const busy = remove.isPending && remove.variables === p.userId
            return (
              <li key={p.userId} className="participant-row">
                <Avatar name={p.displayName} colorKey={p.userId} size={28} online={online.has(p.userId)} />
                <span className="participant-row__name">
                  {p.displayName}
                  {isMe && <span className="muted"> (you)</span>}
                </span>
                {isMe ? (
                  <Button variant="ghost" size="sm" loading={busy} onClick={() => onRemove(p.userId, p.displayName)}>
                    Leave
                  </Button>
                ) : (
                  managesPrivate && (
                    <Button variant="ghost" size="sm" loading={busy} onClick={() => onRemove(p.userId, p.displayName)}>
                      Remove
                    </Button>
                  )
                )}
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}

function AddParticipant({
  workspaceId,
  channel,
  participantIds,
}: {
  workspaceId: string
  channel: Channel
  participantIds: string[]
}) {
  const [userId, setUserId] = useState('')
  const [error, setError] = useState<string>()
  const { data: members } = useMembers(workspaceId, { sort: 'displayName', offset: 0, limit: 100 })
  const add = useJoinChannel(workspaceId)
  const toast = useToast()

  const candidates = members?.items.filter((m) => !participantIds.includes(m.userId)) ?? []

  function onAdd() {
    if (!userId) return
    setError(undefined)
    add.mutate(
      { channelId: channel.id, userId },
      {
        onSuccess: () => setUserId(''),
        onError: (e) => {
          if (e instanceof ApiError && e.code === 'NOT_A_MEMBER') setError('This person is no longer in the workspace.')
          else toast.error(e)
        },
      },
    )
  }

  return (
    <div className="participant-add">
      <SelectField label="Add people" value={userId} onChange={(e) => setUserId(e.target.value)} error={error}>
        <option value="">{candidates.length ? 'Choose a member…' : 'Everyone is already here'}</option>
        {candidates.map((m) => (
          <option key={m.userId} value={m.userId}>
            {m.displayName}
          </option>
        ))}
      </SelectField>
      <Button onClick={onAdd} disabled={!userId} loading={add.isPending}>
        Add
      </Button>
    </div>
  )
}
