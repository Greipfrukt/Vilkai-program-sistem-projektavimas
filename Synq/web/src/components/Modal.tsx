import { useEffect, useId, useRef, type FormEvent, type ReactNode } from 'react'
import { Icon } from './Icon'

const FIRST_FIELD = 'input:not([type="hidden"]):not([readonly]):not(:disabled), textarea:not(:disabled), select:not(:disabled)'

type Props = {
  open: boolean
  title: string
  onClose: () => void
  children: ReactNode
  /** Mygtukai apačioje. Jei pateiktas `onSubmit`, turinys yra forma ir Enter ją pateikia. */
  footer?: ReactNode
  onSubmit?: () => void
}

/**
 * Modalinis langas per natūralų <dialog>: fokusas laikomas viduje, Escape uždaro,
 * paspaudus už lango ribų – taip pat uždaro.
 */
export function Modal({ open, title, onClose, children, footer, onSubmit }: Props) {
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()

  useEffect(() => {
    const dialog = ref.current
    if (!dialog) return
    if (open && !dialog.open) {
      dialog.showModal()
      dialog.querySelector<HTMLElement>(FIRST_FIELD)?.focus()
    }
    if (!open && dialog.open) dialog.close()
  }, [open])

  function handleSubmit(event: FormEvent) {
    event.preventDefault()
    onSubmit?.()
  }

  const content = (
    <>
      <div className="modal__header">
        <h2 className="modal__title" id={titleId}>
          {title}
        </h2>
        <button type="button" className="icon-btn" aria-label="Close" onClick={onClose}>
          <Icon name="x" />
        </button>
      </div>
      <div className="modal__body">{children}</div>
      {footer && <div className="modal__footer">{footer}</div>}
    </>
  )

  return (
    <dialog
      ref={ref}
      className="modal"
      aria-labelledby={titleId}
      onCancel={(event) => {
        event.preventDefault()
        onClose()
      }}
      onClick={(event) => {
        if (event.target === ref.current) onClose()
      }}
    >
      {open && (onSubmit ? <form onSubmit={handleSubmit} noValidate>{content}</form> : content)}
    </dialog>
  )
}
