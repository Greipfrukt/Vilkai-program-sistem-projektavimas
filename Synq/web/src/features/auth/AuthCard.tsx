import type { ReactNode } from 'react'
import { NavLink, useLocation } from 'react-router-dom'
import './auth.css'

/** Bendras prisijungimo ir registracijos rėmas su skirtukais (wireframe 4.1). */
export function AuthCard({ children, footer }: { children: ReactNode; footer: ReactNode }) {
  // perjungiant tab'us neprarandam, kur grįžti po prisijungimo
  const { state } = useLocation()
  return (
    <div className="auth-page">
      <section className="auth-card">
        <div className="auth-card__brand">Synq</div>
        <p className="auth-card__tagline">Team chat in real time</p>
        <nav className="auth-tabs" aria-label="Account">
          <NavLink to="/login" replace state={state}>
            Log in
          </NavLink>
          <NavLink to="/register" replace state={state}>
            Register
          </NavLink>
        </nav>
        {children}
        <p className="auth-card__switch">{footer}</p>
      </section>
    </div>
  )
}
