import { useEffect } from 'react'
import { NavLink, useNavigate } from 'react-router-dom'
import { isSearchShortcut, SEARCH_INPUT_ID } from './shortcut'
import './search.css'
import { Icon } from '../../components/Icon'

export function SearchNavItem({ workspaceId }: { workspaceId: string }) {
  const navigate = useNavigate()
  const path = `/w/${workspaceId}/search`

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (event.defaultPrevented || !isSearchShortcut(event)) {
        return
      }
      event.preventDefault()
      const input = document.getElementById(SEARCH_INPUT_ID)
      if (input instanceof HTMLInputElement) {
        input.focus()
        input.select()
      } else {
        navigate(path)
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [navigate, path])

  return (
    <NavLink to={path} className="nav-item" aria-keyshortcuts="Control+K Meta+K /" title="Search (Ctrl+K)">
      <span className="nav-item__icon" aria-hidden>
        <Icon name="search" />
      </span>
      <span className="nav-item__label">Search</span>
      <kbd className="nav-item__kbd" aria-hidden>
        /
      </kbd>
    </NavLink>
  )
}
