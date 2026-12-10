import { useState } from 'react'
import { errorMessage } from '../../api/client'
import { Button } from '../../components/Button'
import { Alert } from '../../components/EmptyState'
import { Modal } from '../../components/Modal'
import { TextField } from '../../components/TextField'
import type { Message } from './history'
import { MessageText } from './MessageText'

const REASON_MAX_LENGTH = 200

type Props = {
  message: Message
  asModerator: boolean
  names: Map<string, string>
  myUserId: string
  onConfirm: (reason: string | undefined) => Promise<unknown>
  onClose: () => void
}

export function DeleteMessageDialog({ message, asModerator, names, myUserId, onConfirm, onClose }: Props) {
  const [reason, setReason] = useState('')
  const [deleting, setDeleting] = useState(false)
  const [error, setError] = useState<unknown>(null)

  const confirm = async () => {
    if (deleting) {
      return
    }
    setDeleting(true)
    setError(null)
    try {
      await onConfirm(reason.trim() || undefined)
      onClose()
    } catch (e) {
      setError(e)
      setDeleting(false)
    }
  }

  return (
    <Modal
      open
      title={asModerator ? 'Remove message' : 'Delete message'}
      onClose={onClose}
      onSubmit={() => void confirm()}
      footer={
        <>
          <Button type="button" variant="ghost" onClick={onClose}>
            Cancel
          </Button>
          <Button type="submit" variant="danger" disabled={deleting}>
            {deleting ? 'Deleting…' : asModerator ? 'Remove' : 'Delete'}
          </Button>
        </>
      }
    >
      <p>
        {asModerator
          ? `Remove this message by ${message.sender.displayName}? Everyone will see that a moderator removed it.`
          : 'Delete this message? Everyone will see that it was deleted. This cannot be undone.'}
      </p>
      <blockquote className="delete-preview">
        <MessageText text={message.text ?? ''} names={names} myUserId={myUserId} />
      </blockquote>
      {asModerator && (
        <TextField
          label="Reason (optional)"
          hint="Saved in the moderation log."
          maxLength={REASON_MAX_LENGTH}
          showCount
          value={reason}
          onChange={(event) => setReason(event.target.value)}
        />
      )}
      {error !== null && <Alert>{errorMessage(error)}</Alert>}
    </Modal>
  )
}
