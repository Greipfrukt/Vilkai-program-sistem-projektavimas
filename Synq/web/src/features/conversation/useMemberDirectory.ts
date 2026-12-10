import { useMemo } from 'react'
import { useMembers, type Member } from '../workspaces/queries'

const DIRECTORY_QUERY = { sort: 'displayName', offset: 0, limit: 100 } as const

export function useMemberDirectory(workspaceId: string) {
  const { data } = useMembers(workspaceId, DIRECTORY_QUERY)
  return useMemo(() => {
    const members: Member[] = data?.items ?? []
    const names = new Map(members.map((m) => [m.userId, m.displayName]))
    return { members, names }
  }, [data])
}
