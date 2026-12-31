#!/usr/bin/env bash
# The demo: one made-up firm with a week of work. On Windows: scripts\demo.ps1.
#   demo.sh start [address]   first time, or a new version. With an address (demo.midiora.nl): online, with HTTPS.
#   demo.sh reset             everything as it was, with work up to yesterday. Devices have to be paired again.
#   demo.sh codes             who can sign in, the password, and the code of this moment
#   demo.sh stop              off; "start" goes on where it was
#   demo.sh remove            all of it gone, also the passwords
set -euo pipefail
cd "$(dirname "$0")"
export MSYS_NO_PATHCONV=1 # Git Bash on Windows leaves /paths alone
umask 077
mkdir -p state

dc() {
    local files=(-f compose.yml)
    grep -q '^DEMO_ENVIRONMENT=Development$' state/.env && files+=(-f compose.local.yml)
    docker compose --progress quiet --env-file state/.env "${files[@]}" "$@"
}
online() { grep -q '^DEMO_ENVIRONMENT=Production$' state/.env; }
random() { LC_ALL=C tr -dc 'a-km-z2-9' < <(head -c 4096 /dev/urandom) | head -c "$1"; }
say() { echo; echo "== $*"; }
started() { [ -e state/.env ] || { echo "There is no demo here yet. First: start" >&2; exit 1; }; }

settings() {
    local address="${1:-}"
    if [ -e state/.env ]; then
        local now; now="$(sed -n 's/^DEMO_HOST=//p' state/.env)"
        [ -z "$address" ] || [ "$address" = "$now" ] || { echo "This demo runs at $now. First: remove" >&2; exit 1; }
        return
    fi
    if [ -n "$address" ] && ! [[ "$address" =~ ^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$ ]]; then
        echo "Give only the name of the site, such as demo.midiora.nl" >&2; exit 1
    fi
    {
        if [ -n "$address" ]; then
            echo "DEMO_ENVIRONMENT=Production"; echo "DEMO_HOST=$address"; echo "DEMO_ORIGIN=https://$address"
        else
            echo "DEMO_ENVIRONMENT=Development"; echo "DEMO_HOST=localhost"; echo "DEMO_ORIGIN=http://localhost:8090"
        fi
        echo "DEMO_DB_PASSWORD=$(random 32)"; echo "DEMO_APP_DB_PASSWORD=$(random 32)"; echo "DEMO_KEY_PASSWORD=$(random 32)"
        echo "DEMO_PASSWORD=$(random 5)-$(random 5)-$(random 5)-$(random 5)"
    } > state/.env.new
    mv state/.env.new state/.env
}

open() { if online; then dc up -d proxy; fi; }
# Nobody sees a half-filled firm.
shut() { if online; then dc rm -sf proxy; fi; }

first_time() {
    say "Making the firm"
    dc rm -sfv api db; docker volume rm -f midiora-demo_pgdata midiora-demo_anchors > /dev/null
    rm -f state/base.dump* state/people.json
    dc up -d --wait db
    dc run --rm migrate
    dc up -d api
    local made
    made="$(dc run --rm api new-firm --name "Zonnedauw Belastingadvies" --admin-email eva@zonnedauw.example --admin-name "Eva Zonnedauw" --partner)"
    INVITATION="$(sed -n 's/.*\/invitation#//p' <<< "$made" | tr -d '\r')" dc run --rm fill firm
    # Kept, so that a reset brings back the same people with the same authenticator codes.
    dc stop api
    dc exec -T db bash /db/backup.sh /state/base.dump
    touch state/base.done
}

week() { say "Playing a week of work"; dc up -d api; dc run --rm fill week; }

case "${1:-}" in
start)
    settings "${2:-}"
    dc run --rm keys
    if [ -e state/base.done ]; then
        shut
        dc up -d --wait db
        dc stop api
        dc run --rm migrate
        dc up -d api
        dc run --rm fill wait
    else
        shut; first_time; week
    fi
    open
    bash ./demo.sh codes ;;
reset)
    started
    [ -e state/base.done ] || { echo "The first start did not finish. Run start again." >&2; exit 1; }
    shut
    say "Putting the firm back"
    dc rm -sfv api db; docker volume rm -f midiora-demo_pgdata midiora-demo_anchors > /dev/null
    dc up -d --wait db
    dc exec -T db bash /db/restore.sh /state/base.dump
    dc run --rm migrate
    dc run --rm api after-restore > /dev/null
    week
    open
    bash ./demo.sh codes ;;
codes)
    started; dc run --rm --no-deps fill codes ;;
stop)
    started; dc --profile online stop ;;
remove)
    started; dc --profile online --profile tools down -v; rm -rf state; echo "The demo is gone." ;;
*)
    sed -n '3,7s/^# *//p' demo.sh; exit 2 ;;
esac
