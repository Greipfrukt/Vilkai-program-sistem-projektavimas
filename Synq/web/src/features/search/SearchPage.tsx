import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router-dom'
import { ApiError, errorMessage } from '../../api/client'
import { Avatar } from '../../components/Avatar'
import { Button } from '../../components/Button'
import { Alert, EmptyState } from '../../components/EmptyState'
import { Spinner } from '../../components/Spinner'
import { TextField } from '../../components/TextField'
import { useDebouncedValue } from '../../components/useDebouncedValue'
import { Page } from '../../layout/AppLayout'
import type { WorkspaceOutletContext } from '../workspaces/WorkspaceLayout'
import { useSearchMessages } from './queries'
import {
  activeFilterCount,
  buildSearchRequest,
  conversationLabel,
  conversationPath,
  dateRangeError,
  CLEARED_FILTERS,
  filtersFromParams,
  highlightSegments,
  normalizeQuery,
  SEARCH_LIMITS,
  SEARCH_PARAMS,
  searchParamsFor,
  type SearchFilters,
  type SearchHit,
} from './search'
import { SearchFiltersBar } from './SearchFiltersBar'
import { SEARCH_INPUT_ID } from './shortcut'
import './search.css'

function searchFailure(error: unknown): string {
  if (error instanceof ApiError && error.status === 503) {
    return 'Search is temporarily unavailable. Please try again in a moment.'
  }
  return errorMessage(error)
}

function Snippet({ hit }: { hit: SearchHit }) {
  return (
    <p className="search-hit__snippet">
      {highlightSegments(hit.snippet, hit.highlights).map((segment, index) =>
        segment.match ? <mark key={index}>{segment.text}</mark> : <span key={index}>{segment.text}</span>,
      )}
    </p>
  )
}

function SearchHitItem({ workspaceId, hit }: { workspaceId: string; hit: SearchHit }) {
  const created = new Date(hit.createdAtUtc)
  return (
    <li>
      <Link className="search-hit" to={conversationPath(workspaceId, hit)}>
        <Avatar name={hit.sender.displayName} colorKey={hit.sender.userId} size={32} />
        <div className="search-hit__body">
          <div className="search-hit__meta">
            <span className="search-hit__sender">{hit.sender.displayName}</span>
            <span className="search-hit__conversation">{conversationLabel(hit)}</span>
            <time className="search-hit__time muted" dateTime={hit.createdAtUtc} title={created.toLocaleString()}>
              {created.toLocaleDateString()}
            </time>
          </div>
          <Snippet hit={hit} />
        </div>
      </Link>
    </li>
  )
}

export function SearchPage() {
  const { workspace } = useOutletContext<WorkspaceOutletContext>()
  const [params, setParams] = useSearchParams()
  const urlQuery = params.get(SEARCH_PARAMS.q) ?? ''
  const filters = filtersFromParams(params)
  const [text, setText] = useState(urlQuery)
  const debounced = useDebouncedValue(text)
  const written = useRef(urlQuery)

  useEffect(() => {
    if (urlQuery !== written.current) {
      written.current = urlQuery
      setText(urlQuery)
    }
  }, [urlQuery])

  const writeQuery = useCallback(
    (next: string) => {
      written.current = next
      setParams(searchParamsFor(next, filtersFromParams(new URLSearchParams(window.location.search))), {
        replace: true,
      })
    },
    [setParams],
  )

  useEffect(() => {
    const next = normalizeQuery(debounced) ?? ''
    if (next !== (normalizeQuery(written.current) ?? '')) {
      writeQuery(next)
    }
  }, [debounced, writeQuery])

  const changeFilters = (patch: Partial<SearchFilters>) => {
    const current = new URLSearchParams(window.location.search)
    const q = current.get(SEARCH_PARAMS.q) ?? ''
    setParams(searchParamsFor(q, { ...filtersFromParams(current), ...patch }), { replace: true })
  }

  const q = normalizeQuery(urlQuery)
  const dateError = dateRangeError(filters)
  const filtered = activeFilterCount(filters) > 0
  const request = q && !dateError ? buildSearchRequest(q, filters) : null
  const search = useSearchMessages(workspace.id, request)
  const hits = request ? (search.data?.pages.flatMap((page) => page.items) ?? []) : []
  const total = Math.max(search.data?.pages[0]?.total ?? 0, hits.length)
  const refreshing = search.isFetching && !search.isPending && !search.isFetchingNextPage
  const tooShort = text.trim().length > 0 && normalizeQuery(text) === null

  function submit(event: FormEvent) {
    event.preventDefault()
    const next = normalizeQuery(text)
    if (next) {
      writeQuery(next)
    }
  }

  return (
    <Page title="Search" actions={refreshing ? <Spinner label="Searching" /> : null}>
      <form className="search-form" role="search" onSubmit={submit}>
        <TextField
          id={SEARCH_INPUT_ID}
          label="Search messages"
          type="search"
          placeholder="Search messages"
          autoFocus
          value={text}
          maxLength={SEARCH_LIMITS.queryMax}
          hint={tooShort ? `Type at least ${SEARCH_LIMITS.queryMin} characters.` : undefined}
          onChange={(event) => setText(event.target.value)}
        />
      </form>
      <SearchFiltersBar workspaceId={workspace.id} filters={filters} dateError={dateError} onChange={changeFilters} />

      {!q && (
        <EmptyState title="Search messages">Find messages in channels and conversations you can read.</EmptyState>
      )}

      {request && search.isPending && <Spinner size="lg" label="Searching" />}

      {request && search.isError && hits.length === 0 && (
        <Alert>
          {searchFailure(search.error)}{' '}
          <Button variant="ghost" size="sm" onClick={() => search.refetch()}>
            Try again
          </Button>
        </Alert>
      )}

      {request && search.isSuccess && hits.length === 0 && (
        <EmptyState
          title={`No results for “${request.q}”`}
          action={
            filtered ? (
              <Button variant="secondary" size="sm" onClick={() => changeFilters(CLEARED_FILTERS)}>
                Clear filters
              </Button>
            ) : undefined
          }
        >
          {filtered ? 'Try different words or fewer filters.' : 'Try different words.'}
        </EmptyState>
      )}

      {hits.length > 0 && (
        <>
          <p className="search-summary muted" aria-live="polite">
            {total === 1 ? '1 result' : `${total} results`}
          </p>
          <ol className="search-results" aria-busy={search.isFetching}>
            {hits.map((hit) => (
              <SearchHitItem key={hit.messageId} workspaceId={workspace.id} hit={hit} />
            ))}
          </ol>
          {search.isFetchNextPageError && <Alert>{searchFailure(search.error)}</Alert>}
          {search.hasNextPage && (
            <div className="search-more">
              <Button
                variant="secondary"
                size="sm"
                disabled={search.isFetchingNextPage}
                onClick={() => search.fetchNextPage()}
              >
                {search.isFetchingNextPage ? 'Loading…' : 'Load more'}
              </Button>
            </div>
          )}
        </>
      )}
    </Page>
  )
}
