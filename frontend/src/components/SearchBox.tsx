import { useQuery } from "@tanstack/react-query";
import { Search } from "lucide-react";
import { useRef, useState, type FormEvent } from "react";
import { useNavigate } from "react-router-dom";
import { api, unwrap } from "../api/client";
import { useMe } from "../hooks/auth";
import { useDismiss } from "../hooks/dismiss";
import { useChannels } from "../hooks/queries";
import { formatDateTime } from "../lib/format";
import Highlighted from "./Highlighted";
import { CloseButton } from "./ui";

export default function SearchBox({ teamId }: { teamId: number }) {
  const me = useMe();
  const navigate = useNavigate();
  const [text, setText] = useState("");
  const [query, setQuery] = useState("");
  const [channelId, setChannelId] = useState<number | undefined>(undefined);
  const { data: channels = [] } = useChannels(teamId);
  const { data, isFetching, error } = useQuery({
    queryKey: ["search", teamId, query, channelId],
    enabled: query.length >= 2,
    queryFn: () =>
      unwrap(api.GET("/teams/{teamId}/messages/search", { params: { path: { teamId }, query: { q: query, channelId, limit: 20 } } })),
  });

  const root = useRef<HTMLDivElement>(null);
  const open = query.length >= 2;
  useDismiss(open, () => setQuery(""), root);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setQuery(text.trim());
  };

  return (
    <div ref={root} className="relative w-full">
      <form onSubmit={submit} role="search" className="relative">
        <Search size={16} className="pointer-events-none absolute inset-y-0 left-2.5 my-auto text-muted" />
        <input
          className="h-8 w-full rounded-control border border-line-strong bg-white/10 pl-8 pr-3 text-body text-ink placeholder:text-muted hover:bg-white/15"
          aria-label="Search messages"
          placeholder="Search messages"
          title="Type at least 2 characters and press Enter"
          value={text}
          onChange={(e) => setText(e.target.value)}
          minLength={2}
          maxLength={100}
        />
      </form>
      {open && (
        <div className="popover absolute z-40 mt-1 w-full">
          <div className="flex items-center gap-2 border-b border-line px-3 py-1 caption">
            <span className="mr-auto">{isFetching ? "Searching…" : `${data?.items?.length ?? 0} results`}</span>
            <select
              className="max-w-40 rounded-control border border-line-strong bg-surface px-2 py-1 text-ink"
              aria-label="Search in channel"
              value={channelId ?? ""}
              onChange={(e) => setChannelId(e.target.value ? Number(e.target.value) : undefined)}
            >
              <option value="">All channels</option>
              {channels
                .filter((c) => c.isMember !== false)
                .map((c) => (
                  <option key={c.id} value={c.id}>
                    #{c.name}
                  </option>
                ))}
            </select>
            <CloseButton label="Close search" onClick={() => setQuery("")} />
          </div>
          {error && <p className="error-text p-3">Search failed.</p>}
          <ul className="max-h-80 overflow-y-auto">
            {(data?.items ?? []).map((hit) => (
              <li key={hit.messageId}>
                <button
                  className="row"
                  onClick={() => {
                    setQuery("");
                    navigate(`/teams/${teamId}/channels/${hit.channel?.id}?around=${hit.messageId}`);
                  }}
                >
                  <div className="caption">
                    #{hit.channel?.name} · {hit.author?.displayName} · {formatDateTime(hit.createdAt!, me)}
                  </div>
                  <div className="line-clamp-2">
                    <Highlighted text={hit.content ?? ""} ranges={hit.highlights ?? []} />
                  </div>
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}
