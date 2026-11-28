export function Spinner({ size = 'sm', label }: { size?: 'sm' | 'lg'; label?: string }) {
  return (
    <span className={`spinner${size === 'lg' ? ' spinner--lg' : ''}`} role={label ? 'status' : undefined} aria-hidden={!label}>
      {label && <span className="visually-hidden">{label}</span>}
    </span>
  )
}

/** Krovimo būsena, užpildanti visą turimą plotą. */
export function LoadingScreen({ label = 'Loading…' }: { label?: string }) {
  return (
    <div className="center-fill">
      <Spinner size="lg" label={label} />
    </div>
  )
}
