import { useState } from 'react'
import { NavLink } from 'react-router-dom'
import { Avatar } from '../../components/Avatar'
import { Spinner } from '../../components/Spinner'
import { MyInvitationsRailButton } from '../invitations/MyInvitations'
import { CreateWorkspaceDialog } from './CreateWorkspaceDialog'
import { useMyWorkspaces } from './queries'
import './workspaces.css'
import { Icon } from '../../components/Icon'

/** Kairė juosta: mano workspace'ai (FR-008), perjungimas ir „+“ naujam sukurti. */
export function WorkspaceRail() {
  const { data: workspaces, isPending, isError } = useMyWorkspaces()
  const [creating, setCreating] = useState(false)

  return (
    <>
      {isPending && <Spinner label="Loading workspaces" />}
      {isError && (
        <span
          className="rail-error"
          title="Could not load workspaces"
          role="img"
          aria-label="Could not load workspaces"
        >
          !
        </span>
      )}
      {workspaces?.map((w) => (
        <NavLink
          key={w.id}
          to={`/w/${w.id}`}
          className="rail-item"
          title={w.name}
          aria-label={w.name}
        >
          <Avatar name={w.name} colorKey={w.id} size={40} square />
        </NavLink>
      ))}
      <MyInvitationsRailButton />
      <button
        type="button"
        className="rail-item rail-item--add"
        title="Create workspace"
        aria-label="Create workspace"
        onClick={() => setCreating(true)}
      >
        <Icon name="plus" size={20} />
      </button>
      <CreateWorkspaceDialog open={creating} onClose={() => setCreating(false)} />
    </>
  )
}
