import { Button } from '../../components/Button'
import { SelectField, TextField } from '../../components/TextField'
import { useJoinedChannels } from '../channels/queries'
import { useMembers } from '../workspaces/queries'
import { activeFilterCount, CLEARED_FILTERS, type SearchFilters, type SearchSort } from './search'

type Props = {
  workspaceId: string
  filters: SearchFilters
  dateError?: string
  onChange: (patch: Partial<SearchFilters>) => void
}

const SORT_OPTIONS: { value: SearchSort; label: string }[] = [
  { value: 'relevance', label: 'Most relevant' },
  { value: '-createdAtUtc', label: 'Newest first' },
]

export function SearchFiltersBar({ workspaceId, filters, dateError, onChange }: Props) {
  const channels = useJoinedChannels(workspaceId)
  const members = useMembers(workspaceId, { sort: 'displayName', offset: 0, limit: 100 })
  const active = activeFilterCount(filters)

  return (
    <div className="search-filters" role="group" aria-label="Search filters">
      <SelectField
        label="In"
        value={filters.conversationId ?? ''}
        onChange={(event) => onChange({ conversationId: event.target.value || undefined })}
      >
        <option value="">All conversations</option>
        {channels.data?.map((channel) => (
          <option key={channel.id} value={channel.id}>
            # {channel.name}
          </option>
        ))}
      </SelectField>
      <SelectField
        label="From"
        value={filters.senderId ?? ''}
        onChange={(event) => onChange({ senderId: event.target.value || undefined })}
      >
        <option value="">Anyone</option>
        {members.data?.items.map((member) => (
          <option key={member.userId} value={member.userId}>
            {member.displayName}
          </option>
        ))}
      </SelectField>
      <TextField
        label="After"
        type="date"
        value={filters.fromDate ?? ''}
        max={filters.toDate}
        onChange={(event) => onChange({ fromDate: event.target.value || undefined })}
      />
      <TextField
        label="Before"
        type="date"
        value={filters.toDate ?? ''}
        min={filters.fromDate}
        error={dateError}
        onChange={(event) => onChange({ toDate: event.target.value || undefined })}
      />
      <SelectField
        label="Sort by"
        value={filters.sort}
        onChange={(event) => onChange({ sort: event.target.value as SearchSort })}
      >
        {SORT_OPTIONS.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </SelectField>
      {active > 0 && (
        <Button
          variant="ghost"
          size="sm"
          className="search-filters__clear"
          onClick={() => onChange(CLEARED_FILTERS)}
        >
          Clear filters ({active})
        </Button>
      )}
    </div>
  )
}
