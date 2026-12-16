import { useEffect, type ReactNode } from 'react'
import { documentTitle } from '../../layout/pageTitle'
import './auth.css'

/** Bendras prisijungimo ir registracijos rėmas (W-01, W-02). */
type Props = {
  title: string
  pageTitle: string
  children: ReactNode
  footer?: ReactNode
}

export function AuthCard({ title, pageTitle, children, footer }: Props) {
  useEffect(() => {
    document.title = documentTitle(pageTitle)
  }, [pageTitle])

  return (
    <div className="auth-page">
      <section className="auth-card" aria-labelledby="auth-title">
        <h1 className="auth-card__title" id="auth-title">
          {title}
        </h1>
        {children}
        {footer && <p className="auth-card__switch">{footer}</p>}
      </section>
    </div>
  )
}
