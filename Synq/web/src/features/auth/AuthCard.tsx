import type { ReactNode } from 'react'
import './auth.css'

/** Bendras prisijungimo ir registracijos rėmas (W-01, W-02). */
export function AuthCard({ title, children, footer }: { title: string; children: ReactNode; footer: ReactNode }) {
  return (
    <div className="auth-page">
      <section className="auth-card" aria-labelledby="auth-title">
        <h1 className="auth-card__title" id="auth-title">
          {title}
        </h1>
        {children}
        <p className="auth-card__switch">{footer}</p>
      </section>
    </div>
  )
}
