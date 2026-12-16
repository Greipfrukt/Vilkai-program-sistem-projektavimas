import { useQuery } from "@tanstack/react-query";
import { ChevronLeft, ChevronRight } from "lucide-react";
import { useState } from "react";
import { Link } from "react-router-dom";
import { api, unwrap, type Task } from "../api/client";
import { Hint, STATUS_STYLES } from "../components/ui";
import { useMe } from "../hooks/auth";
import { keys, useTeams } from "../hooks/queries";
import { formatMonth, isoDate, STATUS_LABELS, todayIn } from "../lib/format";

const WEEKDAYS = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

export default function CalendarPage() {
  const me = useMe();
  const [month, setMonth] = useState(() => {
    const [year, monthNumber] = todayIn(me).split("-").map(Number);
    return new Date(year, monthNumber - 1, 1);
  });
  const first = isoDate(month);
  const last = isoDate(new Date(month.getFullYear(), month.getMonth() + 1, 0));
  const { data: teams = [] } = useTeams();
  const { data: tasks = [], isLoading, error } = useQuery({
    queryKey: keys.calendar(first, last),
    queryFn: () => unwrap(api.GET("/users/me/tasks", { params: { query: { from: first, to: last } } })).then((r) => r.items ?? []),
  });
  const teamNames = new Map(teams.map((t) => [t.id, t.name]));
  const byDay = Map.groupBy(tasks, (task: Task) => task.dueDate);
  const leading = (month.getDay() + 6) % 7;
  const days = new Date(month.getFullYear(), month.getMonth() + 1, 0).getDate();
  const trailing = (7 - ((leading + days) % 7)) % 7;
  const cells = [...Array(leading).fill(null), ...Array.from({ length: days }, (_, i) => i + 1), ...Array(trailing).fill(null)];
  const today = todayIn(me);
  const shift = (delta: number) => setMonth(new Date(month.getFullYear(), month.getMonth() + delta, 1));

  return (
    <div className="page flex min-h-full flex-col">
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <h1 className="page-title">My calendar</h1>
        <button className="btn-secondary btn-icon" onClick={() => shift(-1)} aria-label="Previous month">
          <ChevronLeft size={16} />
        </button>
        <span className="w-40 text-center font-semibold">{formatMonth(month, me)}</span>
        <button className="btn-secondary btn-icon" onClick={() => shift(1)} aria-label="Next month">
          <ChevronRight size={16} />
        </button>
        {isLoading && <Hint />}
      </div>
      <Hint className="mb-3">
        Tasks assigned to you with a due date, across all your teams.
        {!isLoading && !error && tasks.length === 0 && " Nothing is due this month."}
      </Hint>
      <div className="flex flex-1 flex-col overflow-hidden rounded-panel border border-line">
        <div className="grid grid-cols-7 border-b border-line">
          {WEEKDAYS.map((day) => (
            <div key={day} className="py-1.5 text-center caption font-medium">
              {day}
            </div>
          ))}
        </div>
        {/* The 1px gaps show the line colour behind the cells, which draws the grid. */}
        <div className="grid flex-1 auto-rows-[minmax(6rem,1fr)] grid-cols-7 gap-px bg-line">
        {cells.map((day, index) => {
          const date = day ? isoDate(new Date(month.getFullYear(), month.getMonth(), day)) : "";
          return (
            <div key={index} className={`min-w-0 p-1 text-caption ${day ? "bg-surface" : "bg-canvas"}`}>
              {day && (
                <div className={`mb-1 flex h-6 w-6 items-center justify-center rounded-full font-medium ${date === today ? "bg-accent text-on-accent" : "text-muted"}`}>{day}</div>
              )}
              {(byDay.get(date) ?? []).map((task) => (
                <Link
                  key={task.id}
                  to={`/teams/${task.teamId}/tasks?task=${task.id}`}
                  className={`mb-1 block truncate rounded-control border px-1 ${STATUS_STYLES[task.status ?? "OPEN"]} ${task.status === "DONE" ? "line-through" : ""}`}
                  title={`${teamNames.get(task.teamId) ?? ""} · ${STATUS_LABELS[task.status ?? "OPEN"]}`}
                >
                  {task.title}
                </Link>
              ))}
            </div>
          );
        })}
        </div>
      </div>
    </div>
  );
}
