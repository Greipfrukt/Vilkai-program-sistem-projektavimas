import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { useOutletContext } from 'react-router-dom'
import { errorMessage } from '../../api/client'
import { Avatar } from '../../components/Avatar'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { Spinner } from '../../components/Spinner'
import { SelectField, TextField } from '../../components/TextField'
import { useDebouncedValue } from '../../components/useDebouncedValue'
import { Page } from '../../layout/AppLayout'
import { useCurrentUser } from '../auth/authContext'
import { InviteDialog } from '../invitations/InviteDialog'
import { useOnlineUsers } from '../presence/queries'
import { LeaveWorkspaceDialog } from './LeaveWorkspaceDialog'
import { MemberRole, MemberRowActions } from './MemberActions'
import { memberActions } from './memberPermissions'
import {
  canManageWorkspace,
  keys,
  refreshMembership,
  ROLE_LABEL,
  useMembers,
  type Member,
  type MemberSort,
  type WorkspaceRole,
} from './queries'
import { RemoveMemberDialog } from './RemoveMemberDialog'
import { TransferOwnershipDialog } from './TransferOwnershipDialog'
import type { WorkspaceOutletContext } from './WorkspaceLayout'

const PAGE_SIZE = 50
const SEARCH_MAX = 100

const SORT_OPTIONS: { value: MemberSort; label: string }[] = [
  { value: 'displayName', label: 'Name (A–Z)' },
  { value: '-joinedAtUtc', label: 'Newest members' },
  { value: 'joinedAtUtc', label: 'Oldest members' },
]

/** /w/:workspaceId/members – narių sąrašas su paieška, rolės filtru ir rikiavimu (FR-008). */
export function MembersPage() {
  const { workspace } = useOutletContext<WorkspaceOutletContext>()
  const me = useCurrentUser()
  const online = useOnlineUsers(workspace.id)
  const [search, setSearch] = useState('')
  const [role, setRole] = useState<WorkspaceRole | ''>('')
  const [sort, setSort] = useState<MemberSort>('displayName')
  const [offset, setOffset] = useState(0)
  const [removing, setRemoving] = useState<Member | null>(null)
  const [newOwner, setNewOwner] = useState<Member | null>(null)
  const [leaving, setLeaving] = useState(false)
  const [inviting, setInviting] = useState(false)
  const q = useDebouncedValue(search.trim())

  const { data, error, isPending, isFetching } = useMembers(workspace.id, {
    q: q || undefined,
    role: role || undefined,
    sort,
    offset,
    limit: PAGE_SIZE,
  })

  // kai kažkas prisijungia per kvietimą, skaičius šone būna pasenęs
  const queryClient = useQueryClient()
  const unfilteredTotal = !q && !role ? data?.total : undefined
  useEffect(() => {
    if (unfilteredTotal !== undefined && unfilteredTotal !== workspace.memberCount) {
      void queryClient.invalidateQueries({ queryKey: keys.workspace(workspace.id) })
    }
  }, [unfilteredTotal, workspace.memberCount, workspace.id, queryClient])

  useEffect(() => {
    void queryClient.invalidateQueries({ queryKey: keys.workspace(workspace.id) })
  }, [workspace.id, queryClient])

  const myRow = data?.items.find((m) => m.userId === me.id)
  const myRole = myRow?.role ?? workspace.myRole
  useEffect(() => {
    if (myRole !== workspace.myRole) void refreshMembership(queryClient, workspace.id)
  }, [myRole, workspace.myRole, workspace.id, queryClient])

  // Pakeitus filtrą grįžtame į pirmą puslapį.
  function changeFilter(apply: () => void) {
    apply()
    setOffset(0)
  }

  function onRemoved() {
    setRemoving(null)
    if (data?.items.length === 1 && offset > 0) setOffset(Math.max(0, offset - PAGE_SIZE))
  }

  const filtered = Boolean(q || role)
  const canManage = canManageWorkspace(myRole)
  // El. paštas ateina tik savininkui ir administratoriams
  const showEmail = Boolean(data?.items.some((m) => m.email))
  const from = data && data.items.length > 0 ? data.offset + 1 : 0
  const to = data ? data.offset + data.items.length : 0

  return (
    <Page
      title="Members"
      actions={
        <>
          {isFetching && !isPending && <Spinner label="Updating" />}
          <Button variant="secondary" size="sm" onClick={() => setLeaving(true)}>
            Leave workspace
          </Button>
          {canManage && (
            <Button size="sm" onClick={() => setInviting(true)}>
              Invite people
            </Button>
          )}
        </>
      }
    >
      <div className="members-toolbar">
        <TextField
          label="Search"
          type="search"
          placeholder="Search members"
          value={search}
          maxLength={SEARCH_MAX}
          onChange={(e) => changeFilter(() => setSearch(e.target.value))}
        />
        <SelectField
          label="Role"
          value={role}
          onChange={(e) => changeFilter(() => setRole(e.target.value as WorkspaceRole | ''))}
        >
          <option value="">All roles</option>
          {(Object.keys(ROLE_LABEL) as WorkspaceRole[]).map((r) => (
            <option key={r} value={r}>
              {ROLE_LABEL[r]}
            </option>
          ))}
        </SelectField>
        <SelectField
          label="Sort by"
          value={sort}
          onChange={(e) => changeFilter(() => setSort(e.target.value as MemberSort))}
        >
          {SORT_OPTIONS.map((o) => (
            <option key={o.value} value={o.value}>
              {o.label}
            </option>
          ))}
        </SelectField>
      </div>

      {error && <Alert>{errorMessage(error)}</Alert>}
      {isPending && <Spinner size="lg" label="Loading members" />}

      {data && data.items.length === 0 && (
        <EmptyState title={filtered ? 'No members match your filters' : 'No members yet'}>
          {filtered ? 'Try a different name or role.' : undefined}
        </EmptyState>
      )}

      {data && data.items.length > 0 && (
        <>
          <div className="member-table__wrap">
            <table className="member-table" aria-busy={isFetching}>
              <thead>
                <tr>
                  <th scope="col">Name</th>
                  {showEmail && (
                    <th scope="col" className="member-table__email">
                      Email
                    </th>
                  )}
                  <th scope="col">Role</th>
                  <th scope="col" className="member-table__joined">
                    Joined
                  </th>
                  <th scope="col" className="member-table__action">
                    Action
                  </th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((m) => {
                  const actions = memberActions({ userId: me.id, role: myRole }, m)
                  const joined = new Date(m.joinedAtUtc)
                  return (
                    <tr key={m.userId}>
                      <td>
                        <span className="member-table__who">
                          <Avatar name={m.displayName} colorKey={m.userId} size={32} online={online.has(m.userId)} />
                          <span className="member-table__name">
                            {m.displayName}
                            {m.userId === me.id && <span className="muted"> (you)</span>}
                          </span>
                        </span>
                      </td>
                      {showEmail && <td className="member-table__email muted">{m.email}</td>}
                      <td>
                        <MemberRole workspaceId={workspace.id} member={m} actions={actions} />
                      </td>
                      <td className="member-table__joined muted">
                        <time dateTime={m.joinedAtUtc} title={joined.toLocaleString()}>
                          {joined.toLocaleDateString()}
                        </time>
                      </td>
                      <td className="member-table__action">
                        <MemberRowActions
                          member={m}
                          actions={actions}
                          canManage={canManage}
                          onMakeOwner={() => setNewOwner(m)}
                          onRemove={() => setRemoving(m)}
                        />
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
          <div className="pager">
            <span className="muted">
              {from}–{to} of {data.total}
            </span>
            {(offset > 0 || to < data.total) && (
              <span className="pager__buttons">
                <Button
                  variant="secondary"
                  size="sm"
                  disabled={offset === 0}
                  onClick={() => setOffset(Math.max(0, offset - PAGE_SIZE))}
                >
                  Previous
                </Button>
                <Button
                  variant="secondary"
                  size="sm"
                  disabled={to >= data.total}
                  onClick={() => setOffset(offset + PAGE_SIZE)}
                >
                  Next
                </Button>
              </span>
            )}
          </div>
        </>
      )}

      {removing && (
        <RemoveMemberDialog
          key={removing.userId}
          workspace={workspace}
          member={removing}
          onRemoved={onRemoved}
          onClose={() => setRemoving(null)}
        />
      )}
      {newOwner && (
        <TransferOwnershipDialog
          key={newOwner.userId}
          workspace={workspace}
          member={newOwner}
          onClose={() => setNewOwner(null)}
        />
      )}
      {leaving && <LeaveWorkspaceDialog workspace={workspace} onClose={() => setLeaving(false)} />}
      {inviting && <InviteDialog workspaceId={workspace.id} onClose={() => setInviting(false)} />}
    </Page>
  )
}
