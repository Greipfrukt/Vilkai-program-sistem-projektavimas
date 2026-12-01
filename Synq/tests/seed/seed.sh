#!/usr/bin/env bash
# Seed duomenys demonstracijai ir frontui (P-08). Viskas daroma per gateway REST API – ne SQL'u –
# todėl įvykiai (user.profile-updated, workspace.member-added, channel.created...) teka kaip tikroje sistemoje
# ir kitų servisų projekcijos (Messaging, Search...) gauna tuos pačius duomenis.
#
# Paleidimas (kai `docker compose up` veikia):   ./tests/seed/seed.sh  [http://localhost:8080]
# Kartoti saugu: esami vartotojai prisijungia, esamas workspace nekuriamas iš naujo.
#
# Vartotojai (slaptažodis visiems: Synq-demo-1):
#   alice@synq.test – OWNER      bob@synq.test – MEMBER      carol@synq.test – MEMBER
# Workspace „Vilkai“: #general (PUBLIC, visi), #random (PUBLIC, alice), #vadovybe (PRIVATE, alice + carol)
set -euo pipefail

BASE="${1:-http://localhost:8080}/api/v1"
PASSWORD="Synq-demo-1"
JAR_DIR="$(mktemp -d)"
trap 'rm -rf "$JAR_DIR"' EXIT

# Pirmoji "key":"reikšmė" pora iš JSON (be jq – kad veiktų ir Git Bash, ir macOS).
jget() { sed -n "s/.*\"$1\":\"\([^\"]*\)\".*/\1/p" | head -1; }

# api <vartotojas> <metodas> <kelias> [json]  → išveda kūną; HTTP kodas – faile $JAR_DIR/status
api() {
  local user=$1 method=$2 path=$3 body=${4:-}
  local args=(-sS -o "$JAR_DIR/body" -w "%{http_code}" -X "$method" -b "$JAR_DIR/$user" -c "$JAR_DIR/$user"
              -H "Content-Type: application/json")
  [ -n "$body" ] && args+=(--data "$body")
  curl "${args[@]}" "$BASE$path" > "$JAR_DIR/status"
  cat "$JAR_DIR/body"
}
status() { cat "$JAR_DIR/status"; }

user() {
  local name=$1 display=$2 email="$1@synq.test"
  api "$name" POST /users "{\"email\":\"$email\",\"displayName\":\"$display\",\"password\":\"$PASSWORD\"}" > /dev/null
  if [ "$(status)" = 409 ]; then
    api "$name" POST /sessions "{\"email\":\"$email\",\"password\":\"$PASSWORD\"}" > /dev/null
  fi
  [ "$(status)" = 201 ] || { echo "✗ $email: HTTP $(status) $(cat "$JAR_DIR/body")"; exit 1; }
  api "$name" GET /users/me | jget id
}

ALICE=$(user alice "Alice")
BOB=$(user bob "Bob")
CAROL=$(user carol "Carol")
echo "✓ vartotojai: alice=$ALICE bob=$BOB carol=$CAROL"

EXISTING=$(api alice GET "/workspaces?limit=100" | grep -o '"id":"[^"]*","name":"Vilkai"' | jget id || true)
if [ -n "$EXISTING" ]; then
  echo "✓ workspace „Vilkai“ jau yra ($EXISTING) – nieko nekeičiu"
  exit 0
fi

WS=$(api alice POST /workspaces '{"name":"Vilkai"}' | jget id)
echo "✓ workspace Vilkai=$WS"

channel() { api alice POST "/workspaces/$WS/channels" "{\"name\":\"$1\",\"visibility\":\"$2\"}" | jget id; }
GENERAL=$(channel general PUBLIC)
RANDOM_CH=$(channel random PUBLIC)
PRIVATE=$(channel vadovybe PRIVATE)
echo "✓ kanalai: general=$GENERAL random=$RANDOM_CH vadovybe=$PRIVATE"

join() {
  local name=$1
  local token
  token=$(api alice POST "/workspaces/$WS/invitations" "{\"email\":\"$name@synq.test\"}" | jget link | sed 's#.*/##')
  # Profilio projekcija Workspace'e atsiranda asinchroniškai (per RabbitMQ) – kol jos nėra, gaunamas 503.
  for _ in 1 2 3 4 5 6 7 8 9 10; do
    api "$name" POST "/workspaces/$WS/members" "{\"invitationToken\":\"$token\"}" > /dev/null
    [ "$(status)" != 503 ] && break
    sleep 1
  done
  [ "$(status)" = 201 ] || { echo "✗ $name prisijungimas: HTTP $(status) $(cat "$JAR_DIR/body")"; exit 1; }
}
join bob
join carol
echo "✓ bob ir carol prisijungė per kvietimus"

api bob   POST "/channels/$GENERAL/participants" "{\"userId\":\"$BOB\"}" > /dev/null
api carol POST "/channels/$GENERAL/participants" "{\"userId\":\"$CAROL\"}" > /dev/null
api alice POST "/channels/$PRIVATE/participants" "{\"userId\":\"$CAROL\"}" > /dev/null
echo "✓ dalyviai: #general – visi, #vadovybe – alice + carol"
echo "Paruošta. Prisijunk kaip alice@synq.test / $PASSWORD"
