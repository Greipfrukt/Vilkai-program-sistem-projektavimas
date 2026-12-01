import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { ApiError } from '../../api/client'
import { Button } from '../../components/Button'
import { Modal } from '../../components/Modal'
import { SegmentedControl } from '../../components/SegmentedControl'
import { TextField } from '../../components/TextField'
import { useToast } from '../../components/toastContext'
import { LIMITS, useCreateChannel, type ChannelVisibility } from './queries'

const VISIBILITY_OPTIONS: { value: ChannelVisibility; label: string }[] = [
  { value: 'PUBLIC', label: 'Public' },
  { value: 'PRIVATE', label: 'Private' },
]

const VISIBILITY_HINT: Record<ChannelVisibility, string> = {
  PUBLIC: 'Any workspace member can find and join it.',
  PRIVATE: 'Only people added by an owner or admin can see it.',
}

/** POST /workspaces/{id}/channels – tik OWNER/ADMINISTRATOR (FR-009). */
export function CreateChannelDialog({
  workspaceId,
  open,
  onClose,
}: {
  workspaceId: string
  open: boolean
  onClose: () => void
}) {
  const [name, setName] = useState('')
  const [visibility, setVisibility] = useState<ChannelVisibility>('PUBLIC')
  const [error, setError] = useState<string>()
  const create = useCreateChannel(workspaceId)
  const navigate = useNavigate()
  const toast = useToast()

  function close() {
    setName('')
    setVisibility('PUBLIC')
    setError(undefined)
    create.reset()
    onClose()
  }

  function submit() {
    const value = name.trim()
    if (value.length < LIMITS.channelNameMin) {
      setError(`At least ${LIMITS.channelNameMin} characters.`)
      return
    }
    setError(undefined)
    create.mutate(
      { name: value, visibility },
      {
        onSuccess: (channel) => {
          close()
          navigate(`/w/${workspaceId}/c/${channel.id}`)
        },
        onError: (e) => {
          // Pavadinimas unikalus workspace'e (be didžiųjų/mažųjų raidžių skirtumo, įskaitant archyvuotus).
          if (e instanceof ApiError && e.code === 'CHANNEL_NAME_TAKEN') setError('A channel with this name already exists.')
          else if (e instanceof ApiError && e.fieldError('name')) setError(e.fieldError('name'))
          else toast.error(e)
        },
      },
    )
  }

  return (
    <Modal
      open={open}
      title="Create channel"
      onClose={close}
      onSubmit={submit}
      footer={
        <>
          <Button variant="secondary" onClick={close}>
            Cancel
          </Button>
          <Button type="submit" loading={create.isPending}>
            Create
          </Button>
        </>
      }
    >
      <TextField
        label="Channel name"
        placeholder="e.g. general"
        value={name}
        onChange={(e) => setName(e.target.value)}
        maxLength={LIMITS.channelNameMax}
        showCount
        error={error}
        autoFocus
      />
      <SegmentedControl<ChannelVisibility>
        label="Visibility" value={visibility} options={VISIBILITY_OPTIONS} onChange={setVisibility} />
      <p className="muted" style={{ margin: 0, fontSize: 13 }}>
        {VISIBILITY_HINT[visibility]}
      </p>
    </Modal>
  )
}
