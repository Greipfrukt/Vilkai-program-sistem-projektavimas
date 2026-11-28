type Option<T extends string> = { value: T; label: string }

type Props<T extends string> = {
  label: string
  value: T
  options: Option<T>[]
  onChange: (value: T) => void
}

/** Vieno pasirinkimo jungiklis (pvz. Public / Private). Valdomas rodyklėmis kaip radio grupė. */
export function SegmentedControl<T extends string>({ label, value, options, onChange }: Props<T>) {
  function onKeyDown(event: React.KeyboardEvent<HTMLDivElement>) {
    if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') return
    event.preventDefault()
    const index = options.findIndex((o) => o.value === value)
    const step = event.key === 'ArrowRight' ? 1 : -1
    const next = options[(index + step + options.length) % options.length]
    onChange(next.value)
  }

  return (
    <div className="segmented" role="radiogroup" aria-label={label} onKeyDown={onKeyDown}>
      {options.map((option) => {
        const checked = option.value === value
        return (
          <button
            key={option.value}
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
