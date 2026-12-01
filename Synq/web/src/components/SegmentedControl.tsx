import { useRef } from 'react'

type Option<T extends string> = { value: T; label: string }

type Props<T extends string> = {
  label: string
  value: T
  options: Option<T>[]
  onChange: (value: T) => void
}

const NEXT_KEYS = ['ArrowRight', 'ArrowDown']
const PREV_KEYS = ['ArrowLeft', 'ArrowUp']

/** Vieno pasirinkimo jungiklis (pvz. Public / Private). Valdomas rodyklėmis kaip radio grupė. */
export function SegmentedControl<T extends string>({ label, value, options, onChange }: Props<T>) {
  const buttons = useRef<(HTMLButtonElement | null)[]>([])

  function onKeyDown(event: React.KeyboardEvent<HTMLDivElement>) {
    const step = NEXT_KEYS.includes(event.key) ? 1 : PREV_KEYS.includes(event.key) ? -1 : 0
    if (step === 0) return
    event.preventDefault()
    const index = options.findIndex((o) => o.value === value)
    const nextIndex = (index + step + options.length) % options.length
    onChange(options[nextIndex].value)
    // fokusas turi pereiti kartu su pasirinkimu
    buttons.current[nextIndex]?.focus()
  }

  return (
    <div className="segmented" role="radiogroup" aria-label={label} onKeyDown={onKeyDown}>
      {options.map((option, i) => {
        const checked = option.value === value
        return (
          <button
            key={option.value}
            ref={(el) => {
              buttons.current[i] = el
            }}
            type="button"
            role="radio"
            aria-checked={checked}
            tabIndex={checked ? 0 : -1}
            className="segmented__option"
            onClick={() => onChange(option.value)}
          >
            {option.label}
          </button>
        )
      })}
    </div>
  )
}
