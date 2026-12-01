import { useState } from 'react'
import { ApiError } from '../../api/client'
import { Button } from '../../components/Button'
import { Modal } from '../../components/Modal'
import { TextField } from '../../components/TextField'
import { useToast } from '../../components/toastContext'
import { useAuth, useCurrentUser } from './authContext'
import { LIMITS, validateDisplayName } from './validation'

/** PATCH /users/me – rodomo vardo keitimas. */
export function EditNameDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const user = useCurrentUser()
  const { updateDisplayName } = useAuth()
  const toast = useToast()
  const [value, setValue] = useState(user.displayName)
  const [error, setError] = useState<string>()
  const [saving, setSaving] = useState(false)

  function close() {
    setValue(user.displayName)
    setError(undefined)
    onClose()
  }

  async function save() {
    const name = value.trim()
    const problem = validateDisplayName(name)
    setError(problem)
    if (problem) return
    if (name === user.displayName) return close()

    setSaving(true)
    try {
      await updateDisplayName(name)
      toast.show({ kind: 'success', message: 'Display name updated.' })
      onClose()
    } catch (e) {
      if (e instanceof ApiError && e.fieldError('displayName')) setError(e.fieldError('displayName'))
      else toast.error(e)
    } finally {
      setSaving(false)
    }
  }

  return (
    <Modal
      open={open}
      title="Edit display name"
      onClose={close}
      onSubmit={save}
      footer={
        <>
          <Button variant="secondary" onClick={close}>
            Cancel
          </Button>
          <Button type="submit" loading={saving}>
            Save
          </Button>
        </>
      }
    >
      <TextField
        label="Display name"
        value={value}
        onChange={(e) => setValue(e.target.value)}
        maxLength={LIMITS.displayNameMax}
        showCount
        error={error}
        autoFocus
      />
    </Modal>
  )
}
