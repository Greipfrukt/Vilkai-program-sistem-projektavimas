import { useId, useState } from 'react'
import { Link } from 'react-router-dom'
import { ApiError } from '../../api/client'
import { Button } from '../../components/Button'
import { Modal } from '../../components/Modal'
import { TextField } from '../../components/TextField'
import { useToast } from '../../components/toastContext'
import { validateEmail } from '../auth/validation'
import { useCreateInvitation, type CreatedInvitation } from './queries'
import './invitations.css'

type Props = {
  workspaceId: string
  onClose: () => void
}

export function InviteDialog({ workspaceId, onClose }: Props) {
  const [email, setEmail] = useState('')
  const [error, setError] = useState<string>()
  const [created, setCreated] = useState<CreatedInvitation>()
  const create = useCreateInvitation(workspaceId)
  const toast = useToast()
  const linkId = useId()

  function submit() {
    const problem = validateEmail(email)
    setError(problem)
    if (problem || create.isPending) return

    create.mutate(email.trim(), {
      onSuccess: (invitation) => {
        setCreated(invitation)
        setEmail('')
      },
      onError: (e) => {
        if (e instanceof ApiError && e.code === 'ALREADY_MEMBER') setError('This person is already a member.')
        else if (e instanceof ApiError && e.fieldError('email')) setError(e.fieldError('email'))
        else toast.error(e)
      },
    })
  }

  async function copy() {
    if (!created) return
    try {
      await navigator.clipboard.writeText(created.link)
      toast.show({ kind: 'success', message: 'Link copied.' })
    } catch {
      toast.show({ kind: 'error', message: 'Could not copy. Select the link and copy it manually.' })
    }
  }

  return (
    <Modal
      open
      title="Invite people"
      onClose={onClose}
      onSubmit={submit}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Done
          </Button>
          <Button type="submit" loading={create.isPending}>
            Create invitation
          </Button>
        </>
      }
    >
      <TextField
        label="Email address"
        type="email"
        value={email}
        onChange={(e) => setEmail(e.target.value)}
        error={error}
        hint="One invitation per email. Valid for 7 days and works once."
        maxLength={254}
        autoFocus
      />
      <div className="field">
        <label className="field__label" htmlFor={linkId}>
          Invitation link
        </label>
        <div className="invite-dialog__link">
          <input
            id={linkId}
            className="field__control"
            readOnly
            value={created?.link ?? ''}
            placeholder="Create an invitation to get a link"
            aria-describedby={`${linkId}-msg`}
            onFocus={(e) => e.target.select()}
          />
          <Button variant="secondary" disabled={!created} onClick={() => void copy()}>
            Copy
          </Button>
        </div>
        <div className="field__row">
          <span className="field__hint" id={`${linkId}-msg`}>
            {created
              ? `For ${created.email}. Shown only once, so copy it now.`
              : 'Email sending is not part of V1. Copy the link and send it yourself.'}
          </span>
        </div>
      </div>
      <Link to={`/w/${workspaceId}/invitations`} className="invite-dialog__pending" onClick={onClose}>
        See pending invitations
      </Link>
    </Modal>
  )
}
