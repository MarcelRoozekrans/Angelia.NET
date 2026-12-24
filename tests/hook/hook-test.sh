#!/usr/bin/env bash
# Test for the Claude Code inbox hook, clients/claude-code/angelia-inbox.sh, against a running Angelia.NET server, such
# as the container image in CI. It sends direct messages with the shared secret and checks what the hook prints: the
# unacknowledged messages and the ack line, nothing for an empty inbox, the more-messages line when the batch does not
# reach newest_id, and one line with exit 0 when the server can't be reached or refuses the secret. It also checks that
# the hook never acknowledges and never prints the secret.
#
#   ANGELIA_URL=http://localhost:8080 ANGELIA_SECRET=<secret> tests/hook/hook-test.sh
#
# Needs curl and jq.
set -euo pipefail

url="${ANGELIA_URL:?Set ANGELIA_URL to the server, for example http://localhost:8080}"
secret="${ANGELIA_SECRET:?Set ANGELIA_SECRET to the server secret}"
hook="$(cd "$(dirname "$0")/../.." && pwd)/clients/claude-code/angelia-inbox.sh"
run_id="$(date +%s)-$RANDOM"
subject="hook-subject-$run_id"
printed="$(mktemp)"
trap 'rm -f "$printed"' EXIT

fail() { echo "FAIL: $*" >&2; exit 1; }

# Runs the hook with only the given environment, and keeps everything it prints for the secret check at the end.
run_hook() {
  local output code=0
  output="$(env -i PATH="$PATH" "$@" "$hook")" || code=$?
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

send() { call send "$(jq -cn --arg t "$1" --arg b "$2" --arg s "$subject" '{to:$t,from:"hook-test",body:$b,subject:$s}')" | jq -r .id; }

inbox="hook-$run_id"
settings=(ANGELIA_URL="$url" ANGELIA_NAME="$inbox" ANGELIA_SECRET="$secret" ANGELIA_SUBJECT="$subject")

output="$(run_hook "${settings[@]}")"
[ -z "$output" ] || fail "an empty inbox printed: $output"
echo "ok: an empty inbox prints nothing"

first="$(send "$inbox" "first message")"
second="$(send "$inbox" "second message")"
output="$(run_hook "${settings[@]}")"
grep -qF -e "--- message $first from hook-test at " <<< "$output" || fail "the first message is missing: $output"
grep -qxF "first message" <<< "$output" || fail "the first body is missing: $output"
grep -qxF "second message" <<< "$output" || fail "the second body is missing: $output"
grep -qF "call the Angelia tool \`ack\` with name \"$inbox\" and up_to_id $second." <<< "$output" || fail "the ack line is missing: $output"
if grep -qF "More messages are waiting" <<< "$output"; then fail "a complete batch has the more-messages line: $output"; fi
grep -qF "Every ack and inbox call above acts on the inbox of subject \"$subject\"" <<< "$output" || fail "the subject line is missing: $output"
echo "ok: the hook prints the messages and the ack line"

output="$(run_hook ANGELIA_URL="$url" ANGELIA_NAME="$inbox" ANGELIA_SECRET="$secret")"
[ -z "$output" ] || fail "the secret scope printed another subject's messages: $output"
own="$(call send "$(jq -cn --arg t "$inbox" '{to:$t,from:"hook-test",body:"for the secret scope"}')" | jq -r .id)"
output="$(run_hook ANGELIA_URL="$url" ANGELIA_NAME="$inbox" ANGELIA_SECRET="$secret")"
grep -qxF "for the secret scope" <<< "$output" || fail "the secret scope's message is missing: $output"
grep -qF "up_to_id $own." <<< "$output" || fail "the secret scope's ack line is missing: $output"
grep -qF "acts on the shared secret's own inbox" <<< "$output" || fail "the secret-scope line is missing: $output"
if grep -qxF "first message" <<< "$output"; then fail "the secret scope shows the subject's messages: $output"; fi
echo "ok: without ANGELIA_SUBJECT the hook reads the secret scope"

again="$(call inbox "$(jq -cn --arg n "$inbox" --arg s "$subject" '{name:$n,subject:$s}')")"
[ "$(jq -c '[.messages[].id]' <<< "$again")" = "[$first,$second]" ] || fail "the hook acknowledged: $again"
echo "ok: the hook does not acknowledge"

many="hook-many-$run_id"
for i in $(seq 1 52); do newest="$(send "$many" "message $i")"; done
output="$(run_hook ANGELIA_URL="$url" ANGELIA_NAME="$many" ANGELIA_SECRET="$secret" ANGELIA_SUBJECT="$subject")"
[ "$(grep -c '^--- message ' <<< "$output")" = 50 ] || fail "the batch is not 50 messages"
grep -qF "More messages are waiting, up to id $newest." <<< "$output" || fail "the more-messages line is missing: $output"
grep -qF "until you have acknowledged up to id $newest." <<< "$output" || fail "the more-messages line does not name newest_id: $output"
grep -qF "pass subject \"$subject\" to each call." <<< "$output" || fail "the drain does not keep the subject: $output"
echo "ok: the more-messages line names newest_id when the batch does not reach it"

output="$(run_hook ANGELIA_URL=http://127.0.0.1:9 ANGELIA_NAME="$inbox" ANGELIA_SECRET="$secret" ANGELIA_SUBJECT="$subject")"
[ "$(wc -l <<< "$output")" = 1 ] && grep -q '^Angelia inbox: the server at .* could not be reached\.$' <<< "$output" || fail "unreachable printed: $output"
echo "ok: an unreachable server gives one line and exit 0"

output="$(run_hook ANGELIA_URL="$url" ANGELIA_NAME="$inbox" ANGELIA_SECRET="wrong-$secret" ANGELIA_SUBJECT="$subject")"
[ "$output" = "Angelia inbox: the server refused the secret (HTTP 401)." ] || fail "a wrong secret printed: $output"
echo "ok: a refused secret gives one line and exit 0"

for remote in http://example.com http://localhost@example.com http://127.0.0.1.example.com "http://example.com?@localhost" "http://example.com#@localhost" ftp://example.com; do
  output="$(run_hook ANGELIA_URL="$remote" ANGELIA_NAME="$inbox" ANGELIA_SECRET="$secret")"
  grep -q '^Angelia inbox: ANGELIA_URL must ' <<< "$output" || fail "the hook did not refuse $remote: $output"
done
echo "ok: the hook refuses plain http to another machine"

output="$(run_hook ANGELIA_URL="$url" ANGELIA_NAME="$inbox")"
[ "$(wc -l <<< "$output")" = 1 ] || fail "missing settings printed: $output"
echo "ok: missing settings give one line and exit 0"

if grep -qF "$secret" "$printed"; then fail "the hook printed the secret"; fi
echo "ok: the hook never prints the secret"

echo "Hook test passed."
