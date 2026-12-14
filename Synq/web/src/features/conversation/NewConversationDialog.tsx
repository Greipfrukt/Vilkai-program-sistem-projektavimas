import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { Avatar } from '../../components/Avatar'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { Modal } from '../../components/Modal'
import { Spinner } from '../../components/Spinner'
import { TextField } from '../../components/TextField'
import { useToast } from '../../components/toastContext'
import { useDebouncedValue } from '../../components/useDebouncedValue'
import { useCurrentUser } from '../auth/authContext'
import { useMembers, type Member } from '../workspaces/queries'
import { useCreateConversation } from './queries'
import { Icon } from '../../components/Icon'

export const MAX_OTHER_PARTICIPANTS = 19

type Props = {
  workspaceId: string
  open: boolean
  onClose: () => void
}

export function NewConversationDialog({ workspaceId, open, onClose }: Props) {
  const [query, setQuery] = useState('')
  const [selected, setSelected] = useState<Member[]>([])
  const q = useDebouncedValue(query.trim())
  const me = useCurrentUser()
  const members = useMembers(workspaceId, { q, sort: 'displayName', offset: 0, limit: 50 })
  const create = useCreateConversation(workspaceId)
  const navigate = useNavigate()
  const toast = useToast()

  const candidates = (members.data?.items ?? []).filter((m) => m.userId !== me.id)
  const isSelected = (m: Member) => selected.some((s) => s.userId === m.userId)
  const full = selected.length >= MAX_OTHER_PARTICIPANTS

  function toggle(member: Member) {
    setSelected((current) =>
      current.some((s) => s.userId === member.userId)
        ? current.filter((s) => s.userId !== member.userId)
        : current.length >= MAX_OTHER_PARTICIPANTS
          ? current
          : [...current, member],
    )
  }

  function close() {
    setQuery('')
    setSelected([])
    create.reset()
    onClose()
  }

  function submit() {
    if (selected.length === 0) return
    create.mutate(
      selected.map((m) => m.userId),
      {
        onSuccess: (conversation) => {
          close()
          navigate(`/w/${workspaceId}/d/${conversation.id}`)
        },
        onError: (e) => toast.error(e),
      },
    )
  }

  return (
    <Modal
      open={open}
      title="New message"
      onClose={close}
      onSubmit={submit}
      footer={
        <>
          <Button variant="secondary" onClick={close}>
            Cancel
          </Button>
          <Button type="submit" loading={create.isPending} disabled={selected.length === 0}>
            {selected.length > 1 ? 'Create group' : 'Open conversation'}
          </Button>
        </>
      }
    >
      {selected.length > 0 && (
        <div className="picked" aria-label="Selected people">
          {selected.map((m) => (
            <button key={m.userId} type="button" className="picked__chip" onClick={() => toggle(m)}>
              {m.displayName} <Icon name="x" size={12} />
              <span className="visually-hidden">Remove</span>
            </button>
          ))}
        </div>
      )}
      <TextField
        label="Find people"
        placeholder="Name"
        value={query}
        onChange={(e) => setQuery(e.target.value)}
        hint={`One person for a direct message, up to ${MAX_OTHER_PARTICIPANTS} for a group.`}
        autoFocus
      />
      {full && <Alert kind="info">A group can have at most {MAX_OTHER_PARTICIPANTS + 1} people including you.</Alert>}
      <div className="people-picker" role="group" aria-label="Workspace members">
        {members.isPending && <Spinner label="Loading members" />}
        {members.isError && <Alert>Could not load members.</Alert>}
        {!members.isPending && candidates.length === 0 && <p className="muted">No matching members.</p>}
        {candidates.map((m) => (
          <label key={m.userId} className="people-picker__row">
            <input
              type="checkbox"
              checked={isSelected(m)}
              disabled={!isSelected(m) && full}
              onChange={() => toggle(m)}
            />
            <Avatar name={m.displayName} colorKey={m.userId} size={24} />
            <span>{m.displayName}</span>
          </label>
        ))}
      </div>
    </Modal>
  )
}
