import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { Link } from "react-router-dom";
import { api, unwrap, type Task } from "../api/client";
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
  const { data: tasks = [], isLoading } = useQuery({
    queryKey: keys.calendar(first, last),
    queryFn: () => unwrap(api.GET("/users/me/tasks", { params: { query: { from: first, to: last } } })).then((r) => r.items ?? []),
  });
  const teamNames = new Map(teams.map((t) => [t.id, t.name]));
  const byDay = Map.groupBy(tasks, (task: Task) => task.dueDate);
  const leading = (month.getDay() + 6) % 7;
  const days = new Date(month.getFullYear(), month.getMonth() + 1, 0).getDate();
  const cells = [...Array(leading).fill(null), ...Array.from({ length: days }, (_, i) => i + 1)];
  const today = todayIn(me);
  const shift = (delta: number) => setMonth(new Date(month.getFullYear(), month.getMonth() + delta, 1));

  return (
    <div className="h-full overflow-y-auto p-6">
      <div className="mb-4 flex items-center gap-3">
        <h1 className="text-2xl font-bold">My calendar</h1>
        <button className="btn-secondary" onClick={() => shift(-1)}>
          ‹
        </button>
        <span className="w-40 text-center font-medium">{formatMonth(month, me)}</span>
        <button className="btn-secondary" onClick={() => shift(1)}>
          ›
        </button>
        {isLoading && <span className="text-sm text-slate-500">Loading…</span>}
      </div>
      <p className="mb-3 text-sm text-slate-500">Tasks assigned to you with a due date, across all your teams.</p>
      <div className="grid grid-cols-7 gap-1">
        {WEEKDAYS.map((day) => (
          <div key={day} className="text-center text-xs font-semibold text-slate-500">
            {day}
          </div>
        ))}
        {cells.map((day, index) => {
          const date = day ? isoDate(new Date(month.getFullYear(), month.getMonth(), day)) : "";
          return (
            <div key={index} className={`min-h-24 rounded border p-1 text-xs ${day ? "bg-white" : "border-transparent"} ${date === today ? "border-indigo-400" : "border-slate-200"}`}>
              {day && <div className="mb-1 font-semibold text-slate-500">{day}</div>}
              {(byDay.get(date) ?? []).map((task) => (
                <Link
                  key={task.id}
                  to={`/teams/${task.teamId}/tasks?task=${task.id}`}
                  className={`mb-1 block truncate rounded px-1 py-0.5 ${task.status === "DONE" ? "bg-emerald-100 text-emerald-800 line-through" : "bg-indigo-100 text-indigo-800"}`}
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
  );
}
