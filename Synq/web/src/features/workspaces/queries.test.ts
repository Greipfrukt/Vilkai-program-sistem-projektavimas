import { QueryClient } from '@tanstack/react-query'
import { describe, expect, it } from 'vitest'
import type { Schemas } from '../../api/client'
import { dropLeftWorkspace, keys, refreshMembership, type Workspace } from './queries'

function workspace(id: string): Workspace {
  return {
    id,
    name: id,
    ownerUserId: 'owner',
    myRole: 'MEMBER',
    memberCount: 2,
    createdAtUtc: '2026-12-11T10:00:00Z',
  }
}

function page(...ids: string[]): Schemas['WorkspacePage'] {
  return { items: ids.map(workspace), total: ids.length, offset: 0, limit: 100 }
}

describe('dropLeftWorkspace', () => {
  it('removes the workspace from my list right away', () => {
    const client = new QueryClient()
    client.setQueryData(keys.myWorkspaces, page('a', 'b'))
    dropLeftWorkspace(client, 'a')
    const left = client.getQueryData<Schemas['WorkspacePage']>(keys.myWorkspaces)
    expect(left?.items.map((w) => w.id)).toEqual(['b'])
    expect(left?.total).toBe(1)
  })

  it('keeps the list when the workspace is not in it or nothing is loaded', () => {
    const client = new QueryClient()
    dropLeftWorkspace(client, 'a')
    expect(client.getQueryData(keys.myWorkspaces)).toBeUndefined()
    const loaded = page('b')
    client.setQueryData(keys.myWorkspaces, loaded)
    dropLeftWorkspace(client, 'a')
    expect(client.getQueryData(keys.myWorkspaces)).toBe(loaded)
  })
})

describe('refreshMembership', () => {
  it('marks members, the workspace and my list stale without touching other workspaces', async () => {
    const client = new QueryClient()
    const members = keys.members('a', { sort: 'displayName', offset: 0, limit: 50 })
    const others = keys.members('b', { sort: 'displayName', offset: 0, limit: 50 })
    const all = [members, keys.workspace('a'), keys.myWorkspaces, others]
    all.forEach((key) => client.setQueryData(key, {}))
    await refreshMembership(client, 'a')
    expect(all.map((key) => client.getQueryState(key)?.isInvalidated)).toEqual([true, true, true, false])
  })
})
