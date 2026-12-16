import type { Me } from "../api/client";

const DATE_ORDER: Record<string, Intl.DateTimeFormatOptions> = {
  AUTO: { dateStyle: "medium" },
  DMY: { day: "2-digit", month: "2-digit", year: "numeric" },
  MDY: { month: "2-digit", day: "2-digit", year: "numeric" },
  YMD: { year: "numeric", month: "2-digit", day: "2-digit" },
};

const LOCALES: Record<string, string | undefined> = { AUTO: undefined, DMY: "en-GB", MDY: "en-US", YMD: "sv-SE" };

function hourCycle(me: Me | null): Intl.DateTimeFormatOptions {
  if (me?.timeFormat === "H24") return { hour12: false };
  if (me?.timeFormat === "H12") return { hour12: true };
  return {};
}

export function formatDateTime(value: string, me: Me | null): string {
  const date = new Date(value);
  const locale = LOCALES[me?.dateFormat ?? "AUTO"];
  const timeZone = me?.timeZone ?? undefined;
  const day = date.toLocaleDateString(locale, { ...DATE_ORDER[me?.dateFormat ?? "AUTO"], timeZone });
  const time = date.toLocaleTimeString(locale, { hour: "2-digit", minute: "2-digit", timeZone, ...hourCycle(me) });
  return `${day} ${time}`;
}

export function formatTime(value: string, me: Me | null): string {
  return new Date(value).toLocaleTimeString(LOCALES[me?.dateFormat ?? "AUTO"], {
    hour: "2-digit",
    minute: "2-digit",
    timeZone: me?.timeZone ?? undefined,
    ...hourCycle(me),
  });
}

export function formatDate(value: string, me: Me | null): string {
  const [year, month, day] = value.split("-").map(Number);
  const date = new Date(Date.UTC(year, month - 1, day));
  return date.toLocaleDateString(LOCALES[me?.dateFormat ?? "AUTO"], { ...DATE_ORDER[me?.dateFormat ?? "AUTO"], timeZone: "UTC" });
}

/** Dates written in words. YMD's locale is Swedish, which is right for digits but not for month names. */
function wordLocale(me: Me | null): string | undefined {
  return me?.dateFormat === "YMD" ? undefined : LOCALES[me?.dateFormat ?? "AUTO"];
}

/** Due date without the year unless it is another year, e.g. "Dec 16". */
export function formatShortDate(value: string, me: Me | null): string {
  const year = value.slice(0, 4) === todayIn(me).slice(0, 4) ? undefined : "numeric";
  return new Date(`${value}T00:00:00Z`).toLocaleDateString(wordLocale(me), { day: "numeric", month: "short", year, timeZone: "UTC" });
}

/** Day heading between messages: "Today", "Yesterday" or e.g. "Tuesday, December 15". */
export function formatDay(day: string, me: Me | null): string {
  const today = todayIn(me);
  const date = new Date(`${day}T00:00:00Z`);
  const daysAgo = Math.round((Date.parse(`${today}T00:00:00Z`) - date.getTime()) / 86_400_000);
  if (daysAgo === 0) return "Today";
  if (daysAgo === 1) return "Yesterday";
  const year = day.slice(0, 4) === today.slice(0, 4) ? undefined : "numeric";
  return date.toLocaleDateString(wordLocale(me), { weekday: "long", day: "numeric", month: "long", year, timeZone: "UTC" });
}

/** Month and year in the user's date format, e.g. for the calendar heading. */
export function formatMonth(month: Date, me: Me | null): string {
  return month.toLocaleDateString(LOCALES[me?.dateFormat ?? "AUTO"], { month: "long", year: "numeric" });
}

/** Calendar day (YYYY-MM-DD) of a moment in the user's time zone, falling back to the device's. */
export function dayOf(moment: Date, me: Me | null): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone: me?.timeZone ?? undefined, year: "numeric", month: "2-digit", day: "2-digit" }).format(moment);
}

export function todayIn(me: Me | null): string {
  return dayOf(new Date(), me);
}

export function isoDate(date: Date): string {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
}

export const STATUS_LABELS = { OPEN: "Open", IN_PROGRESS: "In progress", PENDING_REVIEW: "Pending review", DONE: "Done" } as const;

export const AVAILABILITY_LABELS = { AVAILABLE: "Available", BUSY: "Busy", DO_NOT_DISTURB: "Do not disturb" } as const;

export function badge(count: number): string {
  return count > 99 ? "99+" : String(count);
}

/** First letters of the first two words, or the first two letters of a single word. */
export function initials(name: string): string {
  const words: string[] = name.match(/[\p{L}\p{N}]+/gu) ?? [];
  const [first = "", second = ""] = words;
  const letters = second ? [...first].slice(0, 1).concat([...second].slice(0, 1)) : [...first].slice(0, 2);
  return letters.join("").toUpperCase() || "?";
}

const PREVIEW_LENGTH = 100;
const graphemes = typeof Intl !== "undefined" && "Segmenter" in Intl ? new Intl.Segmenter(undefined, { granularity: "grapheme" }) : null;

/** Same rule as the server's reply preview: line breaks become spaces, cut at 100 code points on a grapheme boundary. */
export function previewOf(content: string | null | undefined): string | null {
  if (content == null) return null;
  const flat = content.replace(/[\r\n]+/g, " ");
  const clusters = graphemes ? Array.from(graphemes.segment(flat), (s) => s.segment) : Array.from(flat);
  let result = "";
  let length = 0;
  for (const cluster of clusters) {
    const size = Array.from(cluster).length;
    if (length + size > PREVIEW_LENGTH) break;
    result += cluster;
    length += size;
  }
  return result;
}
