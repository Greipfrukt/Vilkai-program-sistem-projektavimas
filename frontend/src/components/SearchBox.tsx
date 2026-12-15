import { useQuery } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { useNavigate } from "react-router-dom";
import { api, unwrap } from "../api/client";
import { useMe } from "../hooks/auth";
import { useChannels } from "../hooks/queries";
import { formatDateTime } from "../lib/format";
import Highlighted from "./Highlighted";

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

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setQuery(text.trim());
  };

  return (
    <div className="relative w-full max-w-md">
      <form onSubmit={submit} className="flex gap-1">
        <input className="input" placeholder="Search messages (2+ characters)" value={text} onChange={(e) => setText(e.target.value)} maxLength={100} />
        <select
          className="input w-auto max-w-[9rem]"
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
      </form>
      {query.length >= 2 && (
        <div className="absolute z-30 mt-1 w-full rounded-lg border border-slate-200 bg-white shadow-xl">
          <div className="flex justify-between border-b border-slate-100 px-3 py-1 text-xs text-slate-500">
            {isFetching ? "Searching…" : `${data?.items?.length ?? 0} results`}
            <button onClick={() => setQuery("")}>Close</button>
          </div>
          {error && <p className="p-3 text-sm text-red-600">Search failed.</p>}
          <ul className="max-h-80 overflow-y-auto">
            {(data?.items ?? []).map((hit) => (
              <li key={hit.messageId}>
                <button
                  className="block w-full px-3 py-2 text-left text-sm hover:bg-slate-50"
                  onClick={() => {
                    setQuery("");
                    navigate(`/teams/${teamId}/channels/${hit.channel?.id}?around=${hit.messageId}`);
                  }}
                >
                  <div className="text-xs text-slate-500">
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
