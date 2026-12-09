import { useRef, type ReactNode } from 'react'
import { ConnectionBanner } from '../components/ConnectionBanner'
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
export function Page({ title, actions, children }: { title: ReactNode; actions?: ReactNode; children: ReactNode }) {
  const heading = useRef<HTMLHeadingElement>(null)
  usePageTitle(heading)

  return (
    <>
      <header className="main__header">
        <h1 className="main__title" ref={heading}>
          {title}
        </h1>
        {actions && <div style={{ marginLeft: 'auto', display: 'flex', gap: 8 }}>{actions}</div>}
      </header>
      <div className="main__body">{children}</div>
    </>
  )
}
