import { useRef, type ReactNode } from 'react'
import { ConnectionBanner } from '../realtime/ConnectionBanner'
import { useAnnouncement, usePageTitle, useRouteFocus } from './useRouteFocus'
import './layout.css'

export const MAIN_ID = 'main-content'

type Props = {
  /** Kairė juosta su workspace'ais. */
  rail: ReactNode
  /** Šoninis meniu: kanalai, pokalbiai. */
  sidebar: ReactNode
  /** Pagrindinis turinys (dažniausiai <Outlet />). */
  children: ReactNode
}

export function AppLayout({ rail, sidebar, children }: Props) {
  const main = useRef<HTMLElement>(null)
  const announcement = useAnnouncement()
  useRouteFocus(main)

  return (
    <div className="app">
      <a className="skip-link" href={`#${MAIN_ID}`}>
        Skip to content
      </a>
      <nav className="rail" aria-label="Workspaces">
        {rail}
      </nav>
      <aside className="sidebar" aria-label="Sidebar">
        {sidebar}
      </aside>
      <main className="main" id={MAIN_ID} ref={main} tabIndex={-1}>
        <ConnectionBanner />
        {children}
      </main>
      <div className="visually-hidden" role="status" aria-live="polite" aria-atomic="true">
        {announcement}
      </div>
    </div>
  )
}

/** Turinio srities antraštė ir slenkamas kūnas. */
type PageProps = { title: ReactNode; actions?: ReactNode; notice?: ReactNode; children: ReactNode }

export function Page({ title, actions, notice, children }: PageProps) {
  const heading = useRef<HTMLHeadingElement>(null)
  usePageTitle(heading)

  return (
    <>
      <header className="main__header">
        <h1 className="main__title" ref={heading}>
          {title}
        </h1>
        {actions && <div className="main__actions">{actions}</div>}
      </header>
      {notice && (
        <div className="main__notice" role="status">
          {notice}
        </div>
      )}
      <div className="main__body">{children}</div>
    </>
  )
}
