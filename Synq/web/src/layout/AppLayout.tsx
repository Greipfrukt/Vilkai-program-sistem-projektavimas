import type { ReactNode } from 'react'
import { ConnectionBanner } from '../components/ConnectionBanner'
import './layout.css'

type Props = {
  /** Kairė juosta su workspace'ais. */
  rail: ReactNode
  /** Šoninis meniu: kanalai, pokalbiai. */
  sidebar: ReactNode
  /** Pagrindinis turinys (dažniausiai <Outlet />). */
  children: ReactNode
}

export function AppLayout({ rail, sidebar, children }: Props) {
  return (
    <div className="app">
      <nav className="rail" aria-label="Workspaces">
        {rail}
      </nav>
      <aside className="sidebar">{sidebar}</aside>
      <main className="main">
        <ConnectionBanner />
        {children}
      </main>
    </div>
  )
}

/** Turinio srities antraštė ir slenkamas kūnas. */
export function Page({ title, actions, children }: { title: ReactNode; actions?: ReactNode; children: ReactNode }) {
  return (
    <>
      <header className="main__header">
        <h1 className="main__title">{title}</h1>
        {actions && <div style={{ marginLeft: 'auto', display: 'flex', gap: 8 }}>{actions}</div>}
      </header>
      <div className="main__body">{children}</div>
    </>
  )
}
