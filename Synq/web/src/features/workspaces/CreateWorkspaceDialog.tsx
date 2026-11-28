import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { ApiError } from '../../api/client'
import { Button } from '../../components/Button'
import { Modal } from '../../components/Modal'
import { TextField } from '../../components/TextField'
import { useToast } from '../../components/toastContext'
import { LIMITS, useCreateWorkspace } from './queries'

/** POST /workspaces – kūrėjas tampa savininku (FR-004). Sukūrus atidaromas naujas workspace. */
export function CreateWorkspaceDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const [name, setName] = useState('')
  const [error, setError] = useState<string>()
  const create = useCreateWorkspace()
  const navigate = useNavigate()
  const toast = useToast()

  function close() {
    setName('')
    setError(undefined)
    create.reset()
    onClose()
  }

  function submit() {
    const value = name.trim()
    if (value.length < LIMITS.workspaceNameMin) {
      setError(`At least ${LIMITS.workspaceNameMin} characters.`)
      return
    }
    setError(undefined)
    create.mutate(value, {
      onSuccess: (workspace) => {
        close()
        navigate(`/w/${workspace.id}`)
      },
      onError: (e) => {
        if (e instanceof ApiError && e.fieldError('name')) setError(e.fieldError('name'))
        else toast.error(e)
      },
    })
  }

  return (
    <Modal
      open={open}
      title="Create workspace"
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
        label="Workspace name"
        placeholder="e.g. Vilkai team"
        value={name}
        onChange={(e) => setName(e.target.value)}
        maxLength={LIMITS.workspaceNameMax}
        showCount
        error={error}
        hint="You will be the owner."
        autoFocus
      />
    </Modal>
  )
}
