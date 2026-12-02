import { useState } from 'react'
import { ApiError } from '../../api/client'
import { Button } from '../../components/Button'
import { Modal } from '../../components/Modal'
import { TextField } from '../../components/TextField'
import { useToast } from '../../components/toastContext'
import { LIMITS, useUpdateChannel, type Channel } from './queries'

export function ChannelSettingsDialog({
  workspaceId,
  channel,
  open,
  onClose,
}: {
  workspaceId: string
  channel: Channel
  open: boolean
  onClose: () => void
}) {
  const [name, setName] = useState(channel.name)
  const [error, setError] = useState<string>()
  const [confirmArchive, setConfirmArchive] = useState(false)
  const update = useUpdateChannel(workspaceId, channel.id)
  const toast = useToast()

  function close() {
    setName(channel.name)
    setError(undefined)
    setConfirmArchive(false)
    update.reset()
    onClose()
  }

  function rename() {
    const value = name.trim()
    if (value.length < LIMITS.channelNameMin) {
      setError(`At least ${LIMITS.channelNameMin} characters.`)
      return
    }
    if (value === channel.name) return close()
    setError(undefined)
    update.mutate(
      { name: value },
      {
        onSuccess: () => {
          toast.show({ kind: 'success', message: 'Channel renamed.' })
          onClose()
        },
        onError: (e) => {
          if (e instanceof ApiError && e.code === 'CHANNEL_NAME_TAKEN') setError('A channel with this name already exists.')
          else if (e instanceof ApiError && e.fieldError('name')) setError(e.fieldError('name'))
          else toast.error(e)
        },
      },
    )
  }

  function archive() {
    update.mutate(
      { archived: true },
      {
        onSuccess: () => {
          toast.show({ kind: 'success', message: `#${channel.name} archived.` })
          onClose()
        },
        onError: (e) => toast.error(e),
      },
    )
  }

  return (
    <Modal
      open={open}
      title="Channel settings"
      onClose={close}
      onSubmit={rename}
      footer={
        <>
          <Button variant="secondary" onClick={close}>
            Cancel
          </Button>
          <Button type="submit" loading={update.isPending && update.variables?.name !== undefined}>
            Save
          </Button>
        </>
      }
    >
      <TextField
        label="Channel name"
        value={name}
        onChange={(e) => setName(e.target.value)}
        maxLength={LIMITS.channelNameMax}
        showCount
        error={error}
        autoFocus
      />

      <div className="danger-zone">
        <div>
          <strong>Archive channel</strong>
          <p className="muted" style={{ margin: '2px 0 0', fontSize: 13 }}>
            Nobody can post anymore, history stays readable. This can't be undone.
          </p>
        </div>
        {confirmArchive ? (
          <span style={{ display: 'flex', gap: 6 }}>
            <Button variant="ghost" size="sm" onClick={() => setConfirmArchive(false)}>
              No
            </Button>
            <Button
              variant="danger"
              size="sm"
              loading={update.isPending && update.variables?.archived === true}
              onClick={archive}
            >
              Yes, archive
            </Button>
          </span>
        ) : (
          <Button variant="danger" size="sm" onClick={() => setConfirmArchive(true)}>
            Archive
          </Button>
        )}
      </div>
    </Modal>
  )
}
