import { useRef, type ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { usePageTitle } from './useRouteFocus'

type Props = {
  title: string
  children: ReactNode
  to: string
  action: string
}

export function AccessCard({ title, children, to, action }: Props) {
  const heading = useRef<HTMLHeadingElement>(null)
  usePageTitle(heading)

  return (
    <div className="access-page">
      <section className="access-card">
        <h1 className="access-card__title" ref={heading}>
          {title}
        </h1>
        <p className="access-card__text">{children}</p>
        <Link to={to} className="btn btn--primary btn--block">
          {action}
        </Link>
      </section>
    </div>
  )
}
