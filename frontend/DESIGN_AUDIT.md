# UI audit and design system

Based on reading all the frontend code (`src/**/*.tsx`, `src/index.css`), not on screenshots.
Part 1 lists what was inconsistent before the redesign. Sections 1-7 are fixed; **section 8 (behaviour) is still open**.
Part 2 is the design system now in use. The tokens and shared styles are in `src/index.css`, the shared components in `src/components/ui.tsx`.

Paths are relative to `frontend/src/`.

## Part 1: Inconsistencies

### Summary

| Property | Variants before the redesign |
|---|---|
| Colour | 41 shades from 7 hues (slate, indigo, red, amber, emerald, sky, yellow) |
| Font size | 9 (11, 12, 14, 16, 18, 20, 24, 48, 60 px) |
| Corner radius | 4 (4, 6, 8 px, full) |
| Shadow | 4 |
| "Selected" style | 4 |
| Page padding | 4 |
| Destructive confirmation | 3 |

### 1. Colour

1. **No tokens.** Colours are written directly in each component (`text-slate-500` alone appears about 38 times), so changing the accent means editing most files.
2. **Amber has five meanings:** notices (`AppShell`, `TeamsPage`), the pinned bar (`ChannelPage`), review comments (`TaskBoardPage`), the Owner badge (`ui.tsx`), and mentions of you (`MessageItem`).
3. **Highlights use two yellows and amber:** `yellow-200` for search matches, `yellow-100` for a jumped-to message, `amber-200` for mentions.
4. **Online/offline dots differ:** `emerald-500` / `slate-300` in `Avatar`, `emerald-400` / `slate-500` in the member list.
5. **Task status has no consistent colour:** Done is green and everything else indigo in the calendar, plain text in the task dialog, and uncoloured on the board.
6. **Secondary text uses three greys** (`slate-400`, `500`, `600`) with no rule for which to use.
7. **Low contrast (WCAG AA needs 4.5:1):** `slate-400` on white (timestamps, tags) is about 2.6:1. The sidebar's "Online" / "Offline" labels are about 3.1:1.

### 2. Typography

1. **No font is chosen.** The app uses each operating system's default.
2. **Page titles (`h1`) have three styles:**

   | Style | Pages |
   |---|---|
   | 24px bold | Teams, Profile, Calendar |
   | 20px semibold | Task board, Team settings, error pages |
   | 16px semibold | Channel |

3. **Section titles (`h2`) have four styles:** 18px bold (team name in the sidebar), 18px semibold (modals, auth), 16px semibold (cards), 14px semibold grey (board columns).
4. **Small labels have two sizes:** "Channels" and "Members" are 12px, "Online" and "Offline" are 11px.
5. **"Loading…" text varies:** 16px in `App`, `TeamsPage`, `TaskBoardPage`, `ChannelPage` and `TeamLayout`, but 14px in `CalendarPage`.
6. **Error text varies:** 14px from `ErrorText`, 12px in the composer, messages and tag check.

### 3. Spacing and layout

1. **Page padding differs:** Teams 16→24px, Profile and Calendar 24px, Task board 12→16px, Settings 16px. Loading screens use 24 or 32px.
2. **Content width differs:** Profile 512px, Teams and Settings 768px, Calendar and Task board full width.
3. **Space under a card title** is 8px on some cards and 12px on others, even within Team settings.
4. **Scrolling differs:** Calendar, Task board and Settings scroll inside the page area. Teams and Profile have no scroll container, so long content overflows it and the header scrolls away.

### 4. Shape and elevation

1. **Radius is arbitrary:** controls use 6px, cards 8px, and sidebar links, badges, notes and calendar cells 4px. Popovers use both 6px and 8px.
2. **Floating panels use four shadows:** `shadow-xl` (search, notifications, modal), `shadow-lg` (mention list), `shadow` (emoji picker), `shadow-sm` (message toolbar).
3. **Backdrops differ:** 40% behind modals, 50% behind the phone drawer.
4. **Modals and the phone drawer share the same layer** (`z-40`), so which one is on top depends on DOM order.

### 5. Buttons, links and selection

1. **Many buttons bypass the shared `btn-*` styles:** sidebar buttons, close buttons, list rows and the notification bell each have their own padding, radius and hover.
2. **Close buttons differ:** `btn-ghost` in modals and notices, a custom style in the drawer, unstyled in the reply bar (also without an accessible label), and the plain word "Close" in search.
3. **Links are restyled by hand each time.** Most underline on hover, but "Reply" on system messages does not.
4. **"Selected" has four styles:** grey fill (header), indigo fill (sidebar), dark underline (auth tabs), indigo pill (task filters).
5. **Keyboard focus differs:** inputs have an indigo ring, everything else uses the browser default.
6. **"Copy" for invite codes differs:** in the invite dialog it is a secondary button that changes to "Copied". In Team settings it is a ghost button with no feedback.

### 6. Icons

1. **Emoji are used as icons** (✅ ⚙️ 👥 🔔 📌 🔒 ✏️ 🗑 🙂). They look different on every operating system and can't follow the palette.
2. **They are mixed with text characters** (`✕ ☰ ↩ ‹ › + #`), which have different weights and sizes.

Emoji that are content, meaning message reactions, are fine and should stay.

### 7. Repeated elements that don't match

1. **People:** messages show an avatar; the member list, Team settings and channel members don't. `Avatar` has an online indicator that nothing uses.
2. **Initials:** people get the first two letters of their name, teams get the first letter of two words.
3. **Unread counts:** different padding on the bell and channels, and different caps (9+ and 99+).
4. **Invite codes:** shown as `K7Q2-M9XA` at 18px in the dialog, but without the dash at 16px in Team settings.
5. **Role names:** lowercase in badges, capitalised elsewhere ("Make Owner", "Promote to Admin").
6. **Empty states:** Teams, invites and notifications have a message. An empty board, calendar, channel or pinned list shows nothing.

### 8. Behaviour

1. **Destructive actions are confirmed in three ways:**

   | Confirmation | Actions |
   |---|---|
   | Type the team name | Delete team, transfer ownership |
   | Browser `confirm()` | Delete channel |
   | None | Delete task, delete message, remove member, revoke invite, leave team or channel |

2. **Renaming differs:** teams use an inline field, channels a browser `prompt()`.
3. **Form buttons differ:** editing a message offers Save and Cancel; modal forms only have the submit button.
4. **Escape closes** the notification panel, account menu and search results, but not modals.
5. **Message actions only appear on hover**, so they are hard to reach on touch screens.

## Part 2: Design system

### Colour

Contrast of each palette colour, which limits what it can be used for:

| Colour | White text on it | Black text on it | Use |
|---|---|---|---|
| `#1a1534` | 17.5 | 1.2 | Header and team rail |
| `#251f47` | 15.4 | 1.4 | **Sidebar**, strong text on light blue |
| `#333d66` | 10.5 | 2.0 | Accent, hover |
| `#404e7c` | 8.1 | 2.6 | **Accent:** buttons, links, focus, selected item in the sidebar |
| `#86cb92` | 1.9 | 11.0 | Online dot (the only green) |
| `#a9b5dd` | 2.0 | 10.3 | Unread counts and focus on the dark frame, Pending review |
| `#c5cde8` | 1.6 | 13.3 | Mentions of you, search matches |
| `#dde2f1` | 1.3 | 16.2 | Current team, In progress; mixed with white for badges and selected items |

- The header, team rail and sidebar are dark blue; the content beside them is white and flush with the frame.
- Role colours have two sets in `index.css`: the light one (`:root`, `.popover`) and the dark one (`.frame`). The same classes work in both.
- In the sidebar, read channels are dimmed, unread ones bold white, and the selected one is filled with `#404e7c`.
- Main text is near-black. Supporting text uses the single grey `muted`.
- Hover is a neutral grey. `canvas` is the light grey behind white cards (task columns, empty calendar cells).
- Avatars use eight muted colours chosen by user id, the only colours outside the blue palette besides red and the green online dot.
- Components use role names (`accent`, `ink`, `muted`, `line`, `surface`, `hover`) and never raw colours.
- Tailwind's default colours are switched off, so an off-palette class has no effect.
- Task status gets darker as work progresses: Open (outline) → In progress → Pending review → Done (solid accent).

### Typography: Noto Sans

| Role | Size / line height | Weight | Used for |
|---|---|---|---|
| Page title | 24 / 32 | 700 | Every `h1` (channel header: section title size, to save height) |
| Section title | 18 / 28 | 600 | Cards, modals, team name |
| Body | 14 / 20 | 400 | Default text, inputs |
| Button | 13 / 18 | 500 | Buttons, header links, filters |
| Body medium | 14 / 20 | 500 | Form labels, names in lists, task titles |
| Body strong | 14 / 20 | 600 | Message authors, unread and selected items |
| Caption | 12 / 16 | 400, badges 500 | Timestamps, tags, badges, small labels |

The only exception is the large code on error pages (48px). The font is served from our own app, with Lithuanian letters included.

### Spacing, shape and elevation

- **Spacing:** 4, 8, 12, 16, 24, 32px. Page padding is 16px on phones and 24px on larger screens.
- **Content width:** 768px for forms and lists, full width for the board and calendar.
- **Radius:** full (pill) for buttons, header links, filters, badges and dots; 6px for inputs, small items and everything clickable in the team rail and sidebar; 16px for the top left corner of the sidebar; 10px for cards and panels; avatars are 6px rounded squares.
- **Shadow:** none on cards (border only), one shared shadow for everything that floats.

### Components

- **Buttons:** primary, secondary, ghost, danger (red outline, filled on hover); one normal and one small size, plus icon-only.
- **Shared:** link, card, popover, notice, badge, unread count, nav item, avatar, empty state, loading text. A shared confirm dialog comes with section 8.
- **Icons:** one SVG icon set instead of emoji.
- **Focus:** the same accent outline on every interactive element.

### Decisions

1. The accent is `#404e7c`. To change it, edit `--accent`, `--accent-hover` and `--accent-strong` in `src/index.css`.
2. Red (`--danger`) is for errors and destructive actions only.
3. The type scale is 24 / 18 / 14 / 12, plus 13 for buttons.
4. The frame is dark (`#1a1534` header and rail, `#251f47` sidebar) so the white content stands out.
   Consecutive messages of one author within 5 minutes share one avatar and name.
5. Icons come from `lucide-react`. Emoji are only used for reactions.
6. The behaviour issues in section 8 are a separate, later change.
