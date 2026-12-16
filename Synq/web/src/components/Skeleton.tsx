import type { ReactNode } from 'react'

export function Skeleton({ width, height = 12 }: { width: number | string; height?: number }) {
  return <span className="skeleton" style={{ width, height }} />
}

export function SkeletonGroup({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="skeleton-group" role="status">
      <span className="visually-hidden">{label}</span>
      <div className="skeleton-group__shapes" aria-hidden="true">
        {children}
      </div>
    </div>
  )
}
