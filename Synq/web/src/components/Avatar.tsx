const COLORS = ['#3b6fd8', '#8a4fd1', '#d14f87', '#d1784f', '#3f9a6b', '#2f8fa3', '#7a6a3c', '#5a6170']

function initials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean)
  if (parts.length === 0) return '?'
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase()
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase()
}

function colorFor(key: string): string {
  let hash = 0
  for (let i = 0; i < key.length; i++) hash = (hash * 31 + key.charCodeAt(i)) | 0
  return COLORS[Math.abs(hash) % COLORS.length]
}

type Props = {
  name: string
  /** Stabilus raktas spalvai (pvz. userId); pagal nutylėjimą – vardas. */
  colorKey?: string
  size?: number
  /** Presence taškelis: true – online, false – offline, undefined – nerodomas. */
  online?: boolean
  square?: boolean
}

export function Avatar({ name, colorKey, size = 32, online, square = false }: Props) {
  return (
    <span
      className="avatar"
      aria-hidden="true"
      style={{
        width: size,
        height: size,
        fontSize: Math.round(size * 0.38),
        background: colorFor(colorKey ?? name),
        borderRadius: square ? Math.round(size * 0.28) : undefined,
      }}
    >
      {initials(name)}
      {online !== undefined && (
        <span className="avatar__dot" style={{ background: online ? 'var(--c-online)' : 'var(--c-offline)' }} />
      )}
    </span>
  )
}
