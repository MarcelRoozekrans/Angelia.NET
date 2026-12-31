#!/usr/bin/env bash
# Test for the Claude Code inbox hook, clients/claude-code/angelia-inbox.sh, against a running Angelia.NET server, such
# as the container image in CI. The hook reads with an inbox key; the test sends and acknowledges with the shared
# secret, because a key can do neither. It checks what the hook prints: the unacknowledged messages and the ack line,
# nothing for an empty inbox, the more-messages line when the batch does not reach newest_id, and one line with exit 0
# when a setting is missing, the subject does not match the key, the key is refused or the server can't be reached. It
# also checks that the hook never acknowledges, never uses the shared secret and never prints the key.
#
# The keys of a server are fixed when it starts, so the server must be configured with the key, subject and name given
# here. The test acknowledges everything in that inbox, so use one made for the test, never the inbox of a session.
#
#   ANGELIA_URL=http://localhost:8080 ANGELIA_SECRET=<secret> ANGELIA_TEST_INBOX_KEY=<key> \
#     ANGELIA_TEST_SUBJECT=<subject of the key> ANGELIA_TEST_NAME=<inbox name of the key> tests/hook/hook-test.sh
#
# Needs curl and jq.
set -euo pipefail

url="${ANGELIA_URL:?Set ANGELIA_URL to the server, for example http://localhost:8080}"
secret="${ANGELIA_SECRET:?Set ANGELIA_SECRET to the server secret}"
key="${ANGELIA_TEST_INBOX_KEY:?Set ANGELIA_TEST_INBOX_KEY to an inbox key the server is configured with}"
subject="${ANGELIA_TEST_SUBJECT:?Set ANGELIA_TEST_SUBJECT to the subject of that key}"
inbox="${ANGELIA_TEST_NAME:?Set ANGELIA_TEST_NAME to the inbox name of that key}"
hook="$(cd "$(dirname "$0")/../.." && pwd)/clients/claude-code/angelia-inbox.sh"
printed="$(mktemp)"
trap 'rm -f "$printed"' EXIT

fail() { echo "FAIL: $*" >&2; exit 1; }

# Runs the hook with only the given environment, and keeps everything it prints for the leak check at the end.
run_hook() {
  local output code=0
  output="$(env -i PATH="$PATH" "$@" "$hook" 2>&1)" || code=$?
  [ "$code" = 0 ] || fail "the hook exited with $code"
  printf '%s\n' "$output" >> "$printed"
  printf '%s' "$output"
}

call() {
  local body response
  body="$(jq -cn --arg name "$1" --argjson args "$2" '{jsonrpc:"2.0",id:1,method:"tools/call",params:{name:$name,arguments:$args}}')"
  response="$(curl -sS --fail-with-body -X POST "$url/mcp" \
    -H "Authorization: Bearer $secret" \
    -H 'Content-Type: application/json' \
    -H 'Accept: application/json, text/event-stream' \
    -H 'MCP-Protocol-Version: 2025-06-18' \
    --data "$body")" || fail "$1 failed"
  printf '%s\n' "$response" | sed -n 's/^data: //p' | head -n 1 | jq -c '.result.content[0].text | fromjson'
}

send() { call send "$(jq -cn --arg t "$inbox" --arg b "$1" --arg s "$subject" '{to:$t,from:"hook-test",body:$b,subject:$s}')" | jq -r .id; }

read_inbox() { call inbox "$(jq -cn --arg n "$inbox" --arg s "$subject" '{name:$n,subject:$s}')"; }

# Acknowledges everything in the inbox, also what an earlier run left behind.
clear_inbox() {
  local newest
  newest="$(read_inbox | jq -r .newest_id)"
  call ack "$(jq -cn --arg n "$inbox" --arg s "$subject" --argjson id "$newest" '{name:$n,subject:$s,up_to_id:$id}')" > /dev/null
}

settings=(ANGELIA_URL="$url" ANGELIA_NAME="$inbox" ANGELIA_INBOX_KEY="$key" ANGELIA_SUBJECT="$subject")

clear_inbox
output="$(run_hook "${settings[@]}")"
[ -z "$output" ] || fail "an empty inbox printed: $output"
echo "ok: an empty inbox prints nothing"

first="$(send "first message")"
second="$(send "second message")"
# The wrong shared secret shows that the hook does not use it.
output="$(run_hook "${settings[@]}" ANGELIA_SECRET="wrong-secret")"
grep -qF -e "--- message $first from hook-test at " <<< "$output" || fail "the first message is missing: $output"
grep -qxF "first message" <<< "$output" || fail "the first body is missing: $output"
grep -qxF "second message" <<< "$output" || fail "the second body is missing: $output"
grep -qF "call the Angelia tool \`ack\` with name \"$inbox\" and up_to_id $second." <<< "$output" || fail "the ack line is missing: $output"
if grep -qF "More messages are waiting" <<< "$output"; then fail "a complete batch has the more-messages line: $output"; fi
grep -qF "acts on the inbox of subject \"$subject\"" <<< "$output" || fail "the subject line is missing: $output"
grep -qF "signed in as that user, leave subject out" <<< "$output" || fail "the subject line does not say when to leave subject out: $output"
grep -qF "uses the shared secret, pass subject \"$subject\" to each call" <<< "$output" || fail "the subject line does not say when to pass subject: $output"
grep -qF "signed in as someone else, do not acknowledge." <<< "$output" || fail "the subject line does not say when not to acknowledge: $output"
echo "ok: the hook prints the messages and the ack line"

for other in ANGELIA_SUBJECT="$subject-other" ANGELIA_NAME="$inbox-other"; do
  output="$(run_hook "${settings[@]}" "$other")"
  [ "$(wc -l <<< "$output")" = 1 ] && grep -q '^Angelia inbox: the inbox call failed: .* this inbox key is for\.$' <<< "$output" || fail "${other%%=*} of another inbox printed: $output"
done
echo "ok: a subject or name that does not match the key gives one line and no messages"

[ "$(read_inbox | jq -c '[.messages[].id]')" = "[$first,$second]" ] || fail "the hook acknowledged"
echo "ok: the hook does not acknowledge"

clear_inbox
for i in $(seq 1 52); do newest="$(send "message $i")"; done
output="$(run_hook "${settings[@]}")"
[ "$(grep -c '^--- message ' <<< "$output")" = 50 ] || fail "the batch is not 50 messages"
grep -qF "More messages are waiting, up to id $newest." <<< "$output" || fail "the more-messages line is missing: $output"
grep -qF "until you have acknowledged up to id $newest." <<< "$output" || fail "the more-messages line does not name newest_id: $output"
echo "ok: the more-messages line names newest_id when the batch does not reach it"
clear_inbox

# The later value wins in env, so one setting is replaced. Nothing listens on port 9 of this machine.
output="$(run_hook "${settings[@]}" ANGELIA_URL=http://127.0.0.1:9)"
[ "$(wc -l <<< "$output")" = 1 ] && grep -q '^Angelia inbox: the server at .* could not be reached\.$' <<< "$output" || fail "unreachable printed: $output"
echo "ok: an unreachable server gives one line and exit 0"

output="$(run_hook "${settings[@]}" ANGELIA_INBOX_KEY="wrong-$key")"
[ "$output" = "Angelia inbox: the server refused the inbox key (HTTP 401)." ] || fail "a wrong key printed: $output"
echo "ok: a refused key gives one line and exit 0"

for remote in http://example.com http://localhost@example.com http://127.0.0.1.example.com "http://example.com?@localhost" "http://example.com#@localhost" ftp://example.com; do
  output="$(run_hook "${settings[@]}" ANGELIA_URL="$remote")"
  grep -q '^Angelia inbox: ANGELIA_URL must ' <<< "$output" || fail "the hook did not refuse $remote: $output"
done
echo "ok: the hook refuses plain http to another machine"

# The server can't be reached, so a hook that made a call would say that instead. The shared secret is no substitute
# for the key.
for missing in ANGELIA_INBOX_KEY ANGELIA_SUBJECT; do
  output="$(run_hook "${settings[@]}" ANGELIA_URL=http://127.0.0.1:9 ANGELIA_SECRET="$secret" "$missing=")"
  [ "$output" = "Angelia inbox: not set, so the inbox was not read: $missing." ] || fail "without $missing the hook printed: $output"
done
output="$(run_hook ANGELIA_URL="$url")"
[ "$output" = "Angelia inbox: not set, so the inbox was not read: ANGELIA_NAME ANGELIA_INBOX_KEY ANGELIA_SUBJECT." ] || fail "missing settings printed: $output"
echo "ok: a missing setting gives one line that names it, without a call"

if grep -qF -e "$key" -e "$secret" "$printed"; then fail "the hook printed the key or the secret"; fi
echo "ok: the hook never prints the key"

echo "Hook test passed."
