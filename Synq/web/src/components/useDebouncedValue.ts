import { useEffect, useState } from 'react'

/** Grąžina reikšmę tik tada, kai ji nesikeitė `delayMs` – paieškai, kad nebūtų užklausos po kiekvieno klavišo. */
export function useDebouncedValue<T>(value: T, delayMs = 300): T {
  const [debounced, setDebounced] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delayMs)
    return () => clearTimeout(timer)
  }, [value, delayMs])
  return debounced
}
