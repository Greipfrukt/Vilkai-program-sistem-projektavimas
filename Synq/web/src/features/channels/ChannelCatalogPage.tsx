import { useState } from 'react'
import { useNavigate, useOutletContext } from 'react-router-dom'
import { errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { Spinner } from '../../components/Spinner'
import { TextField } from '../../components/TextField'
import { useToast } from '../../components/toastContext'
import { useDebouncedValue } from '../../components/useDebouncedValue'
import { Page } from '../../layout/AppLayout'
import { useCurrentUser } from '../auth/authContext'
import type { WorkspaceOutletContext } from '../workspaces/WorkspaceLayout'
import { LIMITS, useJoinChannel, usePublicChannelCatalog } from './queries'
import './channels.css'

/** /w/:workspaceId/channels – vieši kanalai, prie kurių galiu prisijungti (FR-010). */
export function ChannelCatalogPage() {
  const { workspace } = useOutletContext<WorkspaceOutletContext>()
  const me = useCurrentUser()
  const navigate = useNavigate()
  const toast = useToast()
  const [search, setSearch] = useState('')
  const q = useDebouncedValue(search.trim())
  const { data, error, isPending, isFetching } = usePublicChannelCatalog(workspace.id, q)
  const join = useJoinChannel(workspace.id)

  function onJoin(channelId: string) {
    join.mutate(
      { channelId, userId: me.id },
      {
        onSuccess: () => navigate(`/w/${workspace.id}/c/${channelId}`),
        onError: (e) => toast.error(e),
      },
    )
  }

  return (
    <Page title="Browse channels" actions={isFetching && !isPending ? <Spinner label="Updating" /> : null}>
      <div style={{ maxWidth: 420, marginBottom: 16 }}>
        <TextField
          label="Search public channels"
          type="search"
          placeholder="Channel name"
          value={search}
          maxLength={LIMITS.searchMax}
          onChange={(e) => setSearch(e.target.value)}
        />
      </div>

      {error && <Alert>{errorMessage(error)}</Alert>}
      {isPending && <Spinner size="lg" label="Loading channels" />}

      {data && data.items.length === 0 && (
        <EmptyState title={q ? 'No channels match your search' : 'No more public channels to join'}>
          {q ? 'Try another name.' : 'You are already in every public channel.'}
        </EmptyState>
      )}

      {data && data.items.length > 0 && (
        <ul className="channel-list">
          {data.items.map((c) => {
            const joining = join.isPending && join.variables?.channelId === c.id
            return (
              <li key={c.id} className="channel-row">
                <span className="channel-row__hash" aria-hidden>
                  #
                </span>
                <div style={{ minWidth: 0 }}>
                  <div className="channel-row__name">{c.name}</div>
                  <div className="muted channel-row__meta">
                    {c.participantCount} {c.participantCount === 1 ? 'participant' : 'participants'}
                  </div>
                </div>
                {c.myAccess.isParticipant ? (
                  <Button variant="secondary" size="sm" onClick={() => navigate(`/w/${workspace.id}/c/${c.id}`)}>
                    Open
                  </Button>
                ) : (
                  <Button size="sm" loading={joining} disabled={join.isPending && !joining} onClick={() => onJoin(c.id)}>
                    Join
                  </Button>
                )}
              </li>
            )
          })}
        </ul>
      )}
    </Page>
  )
}
