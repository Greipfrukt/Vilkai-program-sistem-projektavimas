import { useId, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes } from 'react'

type FieldShellProps = {
  id: string
  label: string
  error?: string
  hint?: ReactNode
  count?: string
  children: ReactNode
}

function FieldShell({ id, label, error, hint, count, children }: FieldShellProps) {
  return (
    <div className={`field${error ? ' field--invalid' : ''}`}>
      <label className="field__label" htmlFor={id}>
        {label}
      </label>
      {children}
      {(error || hint || count) && (
        <div className="field__row">
          {error ? (
            <span className="field__error" id={`${id}-msg`} role="alert">
              {error}
            </span>
          ) : (
            hint && (
              <span className="field__hint" id={`${id}-msg`}>
                {hint}
              </span>
            )
          )}
          {count && <span className="field__count">{count}</span>}
        </div>
      )}
    </div>
  )
}

type TextFieldProps = InputHTMLAttributes<HTMLInputElement> & {
  label: string
  error?: string
  hint?: ReactNode
  /** Rodo simbolių skaitiklį „x / maxLength“. */
  showCount?: boolean
}

export function TextField({ label, error, hint, showCount, id, maxLength, value, ...rest }: TextFieldProps) {
  const autoId = useId()
  const inputId = id ?? autoId
  const count = showCount && maxLength ? `${String(value ?? '').length} / ${maxLength}` : undefined

  return (
    <FieldShell id={inputId} label={label} error={error} hint={hint} count={count}>
      <input
        id={inputId}
        className="field__control"
        maxLength={maxLength}
        value={value}
        aria-invalid={error ? true : undefined}
        aria-describedby={error || hint ? `${inputId}-msg` : undefined}
        {...rest}
      />
    </FieldShell>
  )
}

type SelectFieldProps = SelectHTMLAttributes<HTMLSelectElement> & {
  label: string
  error?: string
  hint?: ReactNode
}

export function SelectField({ label, error, hint, id, children, ...rest }: SelectFieldProps) {
  const autoId = useId()
  const selectId = id ?? autoId
  return (
    <FieldShell id={selectId} label={label} error={error} hint={hint}>
      <select id={selectId} className="field__control" aria-invalid={error ? true : undefined} {...rest}>
        {children}
      </select>
    </FieldShell>
  )
}
