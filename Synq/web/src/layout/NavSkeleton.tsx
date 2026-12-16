import { Skeleton, SkeletonGroup } from '../components/Skeleton'

const WIDTHS = [112, 80, 136, 96, 72]

export function NavSkeleton({ label, rows = 3 }: { label: string; rows?: number }) {
  return (
    <SkeletonGroup label={label}>
      {WIDTHS.slice(0, rows).map((width) => (
        <div key={width} className="nav-item nav-item--skeleton">
          <Skeleton width={16} height={16} />
          <Skeleton width={width} />
        </div>
      ))}
    </SkeletonGroup>
  )
}

export function SidebarSkeleton({ label }: { label: string }) {
  return (
    <>
      <div className="sidebar__header">
        <Skeleton width={120} height={16} />
      </div>
      <div className="sidebar__scroll">
        <NavSkeleton label={label} rows={WIDTHS.length} />
      </div>
    </>
  )
}
