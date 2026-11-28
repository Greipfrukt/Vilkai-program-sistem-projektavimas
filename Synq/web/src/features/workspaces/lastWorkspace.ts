// Paskutinis atidarytas workspace – kad grįžus į / atsidarytų tas pats.
// localStorage gali būti nepasiekiamas (privatus režimas), todėl try/catch.
const KEY = 'synq.lastWorkspaceId'

export function rememberWorkspace(workspaceId: string) {
  try {
    localStorage.setItem(KEY, workspaceId)
  } catch {
    // ne bėda
  }
}

export function lastWorkspace(): string | null {
  try {
    return localStorage.getItem(KEY)
  } catch {
    return null
  }
}
