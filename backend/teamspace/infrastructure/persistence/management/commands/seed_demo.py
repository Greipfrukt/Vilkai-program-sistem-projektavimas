"""Fill the database with demo teams, people, conversations and tasks for manual testing.

Everything goes through the application services, so system messages, mentions, notifications and
unread counts come out exactly as they would from real use. A simulated clock spreads the history
over the past week; task due dates are relative to today, so the board and calendar always look current.
"""

import uuid
from datetime import UTC, date, datetime, time, timedelta

from django.core.management.base import BaseCommand, CommandError
from django.db import transaction

from teamspace.container import Container
from teamspace.domain.enums import ChannelType, Role, TaskStatus
from teamspace.infrastructure.persistence.models import EmailVerificationToken, Team, User
from teamspace.infrastructure.realtime.broker import MemoryBroker

DEMO_PASSWORD = "Demo-pass-2026"
DEMO_DOMAIN = "example.com"
PEOPLE = {
    "aiste": "Aistė Petraitytė",
    "tomas": "Tomas Kazlauskas",
    "greta": "Greta Jankauskaitė",
    "lukas": "Lukas Stankevičius",
    "ieva": "Ieva Vasiliauskaitė",
    "mantas": "Mantas Žukauskas",
    "rokas": "Rokas Butkus",
    "simona": "Simona Rimkutė",
}


class SeedClock:
    def __init__(self, start: datetime) -> None:
        self.moment = start

    def now(self) -> datetime:
        return self.moment

    def at(self, moment: datetime) -> None:
        self.moment = max(self.moment, moment)

    def tick(self, minutes: float) -> None:
        self.moment += timedelta(minutes=minutes)


class NoLimits:
    def retry_after(self, key: str, limit: int, window_seconds: int) -> None:
        return None

    def hit(self, key: str, window_seconds: int) -> None:
        pass


class Outbox:
    def send(self, to: str, subject: str, body: str) -> None:
        pass


class Seeder:
    def __init__(self, owner: str, team_name: str, guest: str | None) -> None:
        self.today = date.today()
        self.clock = SeedClock(self._moment(-6, 7, 0))
        self.outbox = Outbox()
        self.c = Container(email=self.outbox, broker=MemoryBroker(), limiter=NoLimits(), clock=self.clock)
        self.ids: dict[str, int] = {}
        self.owner, self.team_name, self.guest = owner, team_name, guest

    # -- helpers ---------------------------------------------------------------------------------
    def _moment(self, day: int, hour: int, minute: int) -> datetime:
        return datetime.combine(self.today + timedelta(days=day), time(hour, minute), tzinfo=UTC)

    def day(self, offset: int, hour: int, minute: int = 0) -> None:
        moment = self._moment(offset, hour, minute)
        if offset == 0:  # today's activity (about two hours of it) must end before the seed runs
            moment = min(moment, datetime.now(UTC) - timedelta(hours=3))
        self.clock.at(moment)

    def due(self, days: int) -> date:
        return self.today + timedelta(days=days)

    def user(self, tag: str, name: str) -> None:
        if existing := User.objects.filter(tag=tag).first():  # demo people are shared by every demo team
            self.ids[tag] = existing.id
            return
        user = self.c.auth.register(f"{tag}@{DEMO_DOMAIN}", tag, name, DEMO_PASSWORD)
        # The verification email only goes out after commit, so confirm the address the way the link would.
        User.objects.filter(id=user.id).update(email_verified_at=self.clock.now())
        EmailVerificationToken.objects.filter(user_id=user.id).update(used_at=self.clock.now())
        self.ids[tag] = user.id

    def join(self, team_id: int, inviter: str, *tags: str) -> None:
        code = self.c.invites.create(self.ids[inviter], team_id).code
        for tag in tags:
            self.clock.tick(7)
            self.c.invites.join(self.ids[tag], code)

    def channel(self, team_id: int, creator: str, name: str, members: tuple[str, ...] = ()) -> int:
        self.clock.tick(2)
        kind = ChannelType.PRIVATE if members else ChannelType.PUBLIC
        return self.c.channels.create(self.ids[creator], team_id, name, kind, [self.ids[t] for t in members]).id

    def say(self, tag: str, channel_id: int, text: str, reply_to: int | None = None, gap: float = 3) -> int:
        self.clock.tick(gap)
        view, _ = self.c.messages.send(self.ids[tag], channel_id, text, str(uuid.uuid4()), reply_to)
        return view.message.id

    def react(self, message_id: int, emoji: str, *tags: str) -> None:
        for tag in tags:
            self.clock.tick(0.5)
            self.c.reactions.add(self.ids[tag], message_id, emoji)

    def task(self, creator: str, team_id: int, title: str, description: str, due: int | None,
             assignee: str | None = None) -> int:
        self.clock.tick(4)
        return self.c.tasks.create(self.ids[creator], team_id, title, description,
                                   self.due(due) if due is not None else None,
                                   self.ids[assignee] if assignee else None).id

    def move(self, tag: str, task_id: int, status: TaskStatus, comment: str | None = None) -> None:
        self.clock.tick(20)
        self.c.tasks.change_status(self.ids[tag], task_id, status, comment)

    def read_up_to(self, message_id: int, channel_id: int, *tags: str) -> None:
        for tag in tags:
            self.c.read_states.move(self.ids[tag], channel_id, message_id)

    # -- the story -------------------------------------------------------------------------------
    def run(self) -> dict[str, str]:
        for tag, name in PEOPLE.items():
            self.user(tag, name)
        owner = self.owner
        for tag in (owner, self.guest):
            if tag and tag not in self.ids:
                self.ids[tag] = User.objects.get(tag=tag).id
        # Without a guest, an owner from outside the demo cast makes Aistė the second Admin.
        second_admin = self.guest or ("aiste" if owner != "aiste" else None)
        joiners = [t for t in ("aiste", "tomas", "greta", "lukas", "ieva", "mantas") if t != owner]
        joiners += [self.guest] if self.guest else []

        studio = self.c.teams.create(self.ids[owner], self.team_name)
        team, general = studio.team.id, studio.general_channel_id
        self.join(team, owner, *joiners)
        self.clock.tick(10)
        for admin in ("tomas", second_admin):
            if admin:
                self.c.members.change_role(self.ids[owner], team, self.ids[admin], Role.ADMIN)
        frontend = self.channel(team, owner, "frontend")
        backend = self.channel(team, owner, "backend")
        random = self.channel(team, owner, "random")
        leaders = ("tomas", second_admin) if second_admin else ("tomas",)
        leadership = self.channel(team, owner, "leadership", leaders)
        design = self.channel(team, owner, "design-review", ("greta", "ieva"))
        everyone = (owner, *joiners)

        # Day -6: kick-off
        self.day(-6, 8, 30)
        welcome = self.say(owner, general, f"Welcome to {self.team_name}! This is our space for the TeamSpace project. "
                                             "Please say hi 👋")
        self.say("tomas", general, "Hi all! I'll look after the backend and the deployment.")
        self.say("greta", general, "Hey! Design and the frontend components are on me.")
        self.say("lukas", general, "Hello! Happy to help wherever, search and notifications sound fun.")
        self.say("ieva", general, "Hi! I'll focus on accessibility and testing.")
        self.say("mantas", general, "Labas! Realtime and WebSockets for me 🚀")
        self.react(welcome, "👋", "tomas", "greta", "lukas", "ieva", "mantas")
        kickoff = self.say(owner, general, "@channel Kick-off meeting tomorrow at 10:00 in room 214. "
                                             "Bring your questions about the spec.", gap=25)
        self.react(kickoff, "👍", "tomas", "greta", "ieva", "mantas")
        self.c.pins.pin(self.ids[owner], general, kickoff)
        if self.guest:
            hello = self.say(owner, general, f"@{self.guest} welcome aboard! Have a look at the task board, "
                                              "some of the tasks are already yours.", gap=10)
            self.react(hello, "🎉", "tomas", "greta")

        ci = self.task(owner, team, "Set up the CI pipeline", "Run ruff, the tests and the frontend build "
                       "on every push to develop.", -3, "tomas")
        board = self.task(owner, team, "Design the task board", "Four columns, drag-free status changes, "
                          "filter for my tasks.", -2, "greta")
        search = self.task(owner, team, "Implement message search", "Case-insensitive substring search "
                           "across the channels a user can see.", 2, "lukas")
        invites_tests = self.task(owner, team, "Write API tests for invites", "Expired, revoked and reused "
                                  "codes, and the join rate limit.", 5, "mantas")
        reconnect = self.task(owner, team, "Fix WebSocket reconnect on token expiry", "The client should "
                              "refresh the token and reconnect without logging the user out.", -1, "mantas")
        self.task(owner, team, "Prepare the demo presentation", "Slides plus a live walkthrough of the "
                  "main flows.", 8)
        self.task(owner, team, "Write the user guide", "Short guide for first-time users.", None)
        a11y = self.task("tomas", team, "Accessibility pass on forms", "Labels, focus order and error "
                         "messages on every form.", 4)
        self.task(owner, team, "Book the room for the final presentation", "Room 214 or the main hall.",
                  0, owner)
        self.task("tomas", team, "Load-test the WebSocket gateway", "Aim for 500 concurrent connections.", 12,
                  "lukas")

        # Day -5: backend talk
        self.day(-5, 9, 15)
        self.say("tomas", backend, "I set up the FastAPI skeleton and the PostgreSQL container. "
                                   "Migrations run with `python manage.py migrate`.")
        question = self.say("lukas", backend, "Nice. Should message search use the trigram index or full-text "
                                              "search?")
        self.say("tomas", backend, "Trigram, we need substring matches. I'll add the index today.", reply_to=question)
        bug = self.say("mantas", backend, "@tomas the WebSocket keeps disconnecting on my machine after "
                                          "about 30 seconds", gap=40)
        self.say("tomas", backend, "That's the ping timeout. Pull the latest develop, it's fixed there.",
                 reply_to=bug)
        thanks = self.say("mantas", backend, "Works now, thanks!")
        self.react(thanks, "🎉", "tomas", "lukas")
        self.move("tomas", ci, TaskStatus.IN_PROGRESS)
        self.move("greta", board, TaskStatus.IN_PROGRESS)

        # Day -4: frontend feedback, an edit and a deleted message
        self.day(-4, 10, 0)
        draft = self.say("greta", frontend, "First draft of the channel view is up. Feedback welcome!")
        self.react(draft, "🔥", "ieva", "lukas", owner)
        divider = self.say("ieva", frontend, "Looks great. Could the unread divider be more visible?")
        answer = self.say("greta", frontend, "Good point, I'll make it red.", reply_to=divider)
        self.clock.tick(5)
        self.c.messages.edit(self.ids["greta"], answer, "Good point, I'll make it red and label it NEW.")
        self.say("lukas", frontend, "@greta the mention highlight is hard to see on a bright screen 😅")
        oops = self.say("greta", frontend, "ignore this, wrong channel")
        self.clock.tick(1)
        self.c.messages.delete(self.ids["greta"], oops)
        self.move("tomas", ci, TaskStatus.PENDING_REVIEW)
        self.move(owner, ci, TaskStatus.DONE)
        self.move("mantas", reconnect, TaskStatus.IN_PROGRESS)
        self.move("lukas", search, TaskStatus.IN_PROGRESS)

        # Day -3: private channels and the random channel
        self.day(-3, 11, 30)
        guests = " ".join(f"@{t}" for t in leaders)
        self.say(owner, leadership, f"{guests} let's review the sprint scope on Thursday. "
                                      "I think the native app has to wait.")
        self.say("tomas", leadership, "Agreed. Web first, push notifications later.")
        self.say("greta", design, "@ieva can you check the new colour palette before Thursday?")
        self.say("ieva", design, "On it, I'll check the contrast ratios too.")
        pizza = self.say("mantas", random, "Who's up for pizza on Friday? 🍕", gap=60)
        self.react(pizza, "🍕", owner, "greta", "lukas", "ieva")
        self.say("ieva", random, "Count me in!", reply_to=pizza)
        link = self.say("lukas", random, "Good read on scaling WebSockets with Redis pub/sub: "
                                         "https://redis.io/docs/latest/develop/interact/pubsub/")
        self.c.pins.pin(self.ids[owner], random, link)
        self.c.tasks.take(self.ids["ieva"], a11y)
        self.move("ieva", a11y, TaskStatus.IN_PROGRESS)

        # Day -2: reviews
        self.day(-2, 14, 0)
        self.move("mantas", reconnect, TaskStatus.PENDING_REVIEW)
        self.move(owner, reconnect, TaskStatus.IN_PROGRESS,
                  "Reconnect still fails when the laptop wakes from sleep.")
        self.say("mantas", backend, f"@{owner} thanks for the review, I can reproduce the sleep case. On it.")
        self.move("greta", board, TaskStatus.PENDING_REVIEW)
        self.move("mantas", invites_tests, TaskStatus.IN_PROGRESS)
        self.move("mantas", invites_tests, TaskStatus.PENDING_REVIEW)

        # Day -1: staging deploy; everyone has read everything up to here
        self.day(-1, 16, 0)
        staging = self.say("tomas", general, "@channel Deployment to staging is done, please test registration "
                                             "and invites.")
        self.react(staging, "🚀", owner, "greta", "lukas")
        last_general = self.say(owner, general, "Great work everyone! 🎉")
        for channel_id, last, readers in (
            (general, last_general, everyone), (backend, thanks, everyone), (frontend, oops, everyone),
            (random, link, everyone),
        ):
            self.read_up_to(last, channel_id, *readers)

        # Today: fresh activity that shows as unread
        self.day(0, 8, 0)
        report = self.say("ieva", general, "Found a bug: the notification panel hides behind the chat.")
        self.say("greta", general, "Fixed, it's in develop now.", reply_to=report)
        self.say("lukas", frontend, "@greta @ieva search results now highlight the matched text. "
                                    "Try searching for \"divider\".")
        self.say("mantas", backend, "Reconnect after sleep works now, sending it back for review.")
        self.move("mantas", reconnect, TaskStatus.PENDING_REVIEW)

        tasks_for_guest = []
        if self.guest:
            tasks_for_guest.append(self.task(owner, team, "Review the GDPR checklist", "Data export, account "
                                             "deletion and retention periods.", 3, self.guest))
            monitoring = self.task(owner, team, "Set up error monitoring", "Log unhandled errors with "
                                   "request context.", 10, self.guest)
            self.move(self.guest, monitoring, TaskStatus.IN_PROGRESS)
            self.say("tomas", general, f"@{self.guest} could you take a look at the staging logs when you "
                                       "have a minute?")

        # Second team, so the calendar and team switching have something to show
        self.day(0, 9, 0)
        if Team.objects.filter(name="Thesis Group", owner_id=self.ids["rokas"]).exists():
            return self._finish(owner, team)
        thesis = self.c.teams.create(self.ids["rokas"], "Thesis Group")
        self.join(thesis.team.id, "rokas", "aiste", "ieva", *([self.guest] if self.guest else []))
        self.say("rokas", thesis.general_channel_id, "Let's keep the thesis work here. Deadlines are on the "
                                                     "task board.")
        self.task("rokas", thesis.team.id, "Collect sources for chapter 2", "At least 15 peer-reviewed "
                  "sources.", 6, "aiste")
        self.task("rokas", thesis.team.id, "Draft the methodology section", "", 12, "ieva")
        if self.guest:
            self.task("rokas", thesis.team.id, "Proofread the introduction", "", 7, self.guest)

        return self._finish(owner, team)

    def _finish(self, owner: str, team: int) -> dict[str, str]:
        invite = self.c.invites.create(self.ids[owner], team)
        if self.clock.now() > datetime.now(UTC):
            raise RuntimeError("The simulated clock ran past the current time.")
        return {"team": self.team_name, "invite": invite.code}


class Command(BaseCommand):
    help = "Create a demo team with people, conversations and tasks for manual testing."

    def add_arguments(self, parser):
        parser.add_argument("--owner", metavar="TAG", default="aiste",
                            help="Tag of the account that owns the demo team (default: the demo user @aiste).")
        parser.add_argument("--team", metavar="NAME", help="Name of the demo team (default: BEAM Studio, or "
                                                            "'<Owner> Studio' with --owner).")
        parser.add_argument("--include", metavar="TAG",
                            help="Tag of an existing account to add to the demo teams (as an Admin).")

    def handle(self, *args, **options):
        owner, guest = options["owner"], options["include"]
        for tag in (owner, guest):
            if tag and tag not in PEOPLE and not User.objects.filter(tag=tag).exists():
                raise CommandError(f"No account with the tag @{tag}.")
        if guest and guest in (owner, *PEOPLE):
            raise CommandError("--include takes an account that is neither the owner nor a demo user.")
        name = options["team"] or ("BEAM Studio" if owner == "aiste" else f"{owner.capitalize()} Studio")
        if Team.objects.filter(name=name, owner__tag=owner).exists():
            raise CommandError(f"@{owner} already owns a team called {name!r}; pass --team with another name.")
        with transaction.atomic():
            result = Seeder(owner, name, guest).run()
        self.stdout.write(self.style.SUCCESS(f"Demo team {name!r} created, owned by @{owner}."))
        self.stdout.write(f"Demo accounts: {', '.join(f'{t}@{DEMO_DOMAIN}' for t in PEOPLE)}")
        self.stdout.write(f"Their password: DEMO_PASSWORD in {__file__}")
        self.stdout.write(f"To test joining, use the invite code {result['invite']} for {result['team']}.")
