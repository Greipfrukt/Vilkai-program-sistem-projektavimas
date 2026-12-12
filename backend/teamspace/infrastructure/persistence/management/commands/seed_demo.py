"""Create demo accounts and a demo team for presentations and manual testing (Trello D06).

    python manage.py seed_demo

The data goes through the real services, so system messages, read states, mentions and
notifications look exactly as they would after real use. Running it again does nothing if
the demo team already exists. Never run it against production.
"""

from datetime import timedelta
from uuid import uuid4

from django.core.management.base import BaseCommand, CommandError
from django.db import transaction

from teamspace.container import Container
from teamspace.domain.enums import ChannelType, Role, TaskStatus
from teamspace.infrastructure.adapters import ConsoleEmailSender
from teamspace.infrastructure.persistence.models import Team, User
from teamspace.infrastructure.realtime.broker import MemoryBroker

PASSWORD = "demo-password"
TEAM_NAME = "Vilkai (demo)"
PEOPLE = [
    ("pijus", "Pijus Čepaitis"),
    ("rokas", "Rokas Braidokas"),
    ("augis", "Augustinas Punis"),
    ("arturas", "Artūras Semenčiuk"),
]


class Command(BaseCommand):
    help = "Create demo users (password: demo-password) and a populated demo team."

    def handle(self, *args, **options):
        if Team.objects.filter(name=TEAM_NAME).exists():
            self.stdout.write(f"'{TEAM_NAME}' already exists, nothing to do.")
            return
        taken = list(User.objects.filter(tag__in=[tag for tag, _ in PEOPLE]).values_list("tag", flat=True))
        if taken:
            raise CommandError(f"Demo tags already used by other accounts: {', '.join(taken)}")

        c = Container(email=ConsoleEmailSender(), broker=MemoryBroker())
        with transaction.atomic():
            ids = {}
            for tag, name in PEOPLE:
                user = c.auth.register(f"{tag}@demo.teamspace.test", tag, name, PASSWORD)
                ids[tag] = user.id
            User.objects.filter(id__in=ids.values()).update(email_verified_at=c.clock.now())
            pijus, rokas, augis, arturas = (ids[tag] for tag, _ in PEOPLE)

            team = c.teams.create(pijus, TEAM_NAME)
            team_id, general = team.team.id, team.general_channel_id
            code = c.invites.create(pijus, team_id).code
            for user_id in (rokas, augis, arturas):
                c.invites.join(user_id, code)
            c.members.change_role(pijus, team_id, arturas, Role.ADMIN)

            frontend = c.channels.create(pijus, team_id, "frontend", ChannelType.PUBLIC, []).id
            backend = c.channels.create(arturas, team_id, "backend", ChannelType.PRIVATE, [rokas]).id

            def say(user_id, channel_id, text, parent=None):
                return c.messages.send(user_id, channel_id, text, str(uuid4()), parent)[0].message.id

            kickoff = say(pijus, general, "Welcome to TeamSpace! Sprint 1 deadline is in two weeks.")
            c.pins.pin(pijus, general, kickoff)
            c.reactions.add(rokas, kickoff, "👍")
            c.reactions.add(augis, kickoff, "🎉")
            question = say(rokas, general, "@pijus should the data model include read states?")
            say(pijus, general, "Yes, one row per user and channel.", question)
            say(augis, frontend, "Wireframes for the task board are ready for review.")
            say(arturas, backend, "API contract draft is in the repo, @rokas please check the error codes.")

            today = c.clock.now().date()
            contract = c.tasks.create(arturas, team_id, "Write API contract", "OpenAPI for all endpoints.",
                                      today + timedelta(days=3), rokas)
            c.tasks.change_status(rokas, contract.id, TaskStatus.IN_PROGRESS, None)
            c.tasks.change_status(rokas, contract.id, TaskStatus.PENDING_REVIEW, None)
            board = c.tasks.create(pijus, team_id, "Build task board UI", "", today + timedelta(days=7), augis)
            c.tasks.change_status(augis, board.id, TaskStatus.IN_PROGRESS, None)
            c.tasks.create(pijus, team_id, "Write README", "Setup and demo instructions.", None, None)
            done = c.tasks.create(pijus, team_id, "Set up CI", "", today - timedelta(days=1), rokas)
            for status in (TaskStatus.IN_PROGRESS, TaskStatus.PENDING_REVIEW):
                c.tasks.change_status(rokas, done.id, status, None)
            c.tasks.change_status(pijus, done.id, TaskStatus.DONE, None)

        self.stdout.write(self.style.SUCCESS(f"Created '{TEAM_NAME}'. Log in as any of:"))
        for tag, name in PEOPLE:
            role = "Owner" if tag == "pijus" else "Admin" if tag == "arturas" else "Member"
            self.stdout.write(f"  {tag}@demo.teamspace.test / {PASSWORD}  ({name}, {role})")
