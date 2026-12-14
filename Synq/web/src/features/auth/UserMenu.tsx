import { useState } from 'react'
import { Avatar } from '../../components/Avatar'
import { Button } from '../../components/Button'
import { useToast } from '../../components/toastContext'
import { useAuth, useCurrentUser } from './authContext'
import { EditNameDialog } from './EditNameDialog'

/** Šoninio meniu apačia: kas prisijungęs, vardo keitimas, atsijungimas. */
export function UserMenu() {
  const user = useCurrentUser()
  const { signOut } = useAuth()
  const toast = useToast()
  const [editing, setEditing] = useState(false)
  const [signingOut, setSigningOut] = useState(false)

  async function onSignOut() {
    setSigningOut(true)
    try {
      await signOut()
    } catch (e) {
      toast.error(e)
      setSigningOut(false)
    }
  }

  return (
    <div className="user-menu">
      <Avatar name={user.displayName} colorKey={user.id} size={36} online />
      <div className="user-menu__who">
        <div className="user-menu__name" title={user.displayName}>
          {user.displayName}
        </div>
        <div className="user-menu__email muted" title={user.email}>
          {user.email}
        </div>
      </div>
      <div className="user-menu__actions">
        <Button variant="ghost" size="sm" onClick={() => setEditing(true)}>
          Edit name
        </Button>
        <Button variant="ghost" size="sm" onClick={onSignOut} loading={signingOut}>
          Sign out
        </Button>
      </div>
      {/* key: atidarant iš naujo laukas prasideda nuo dabartinio vardo */}
      <EditNameDialog key={user.displayName} open={editing} onClose={() => setEditing(false)} />
    </div>
  )
}
