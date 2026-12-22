#!/usr/bin/env bash
# Smoke test for a running Angelia.NET server, such as the container image in CI. It speaks MCP over Streamable HTTP
# with curl: initialize, tools/list, post and read. It also checks the open health checks, that a request without the
# secret gets 401, and that the removed path form /mcp/<secret> gets 401 too.
#
#   ANGELIA_URL=http://localhost:8080 ANGELIA_SECRET=<secret> tests/smoke/smoke.sh
#
# Needs curl and jq. The secret is sent as a bearer header and never printed.
set -euo pipefail

url="${ANGELIA_URL:?Set ANGELIA_URL to the server, for example http://localhost:8080}"
secret="${ANGELIA_SECRET:?Set ANGELIA_SECRET to the server secret}"
channel="smoke-$(date +%s)-$RANDOM"

fail() { echo "FAIL: $*" >&2; exit 1; }

# Sends one JSON-RPC request and prints the JSON of its response. The server answers as server-sent events, so the
# result is the data line of the event.
rpc() {
  local body response
  body="$1"
  response="$(curl -sS --fail-with-body -X POST "$url/mcp" \
    -H "Authorization: Bearer $secret" \
    -H 'Content-Type: application/json' \
    -H 'Accept: application/json, text/event-stream' \
    -H 'MCP-Protocol-Version: 2025-06-18' \
    --data "$body")" || fail "request failed: $body"
  printf '%s\n' "$response" | sed -n 's/^data: //p' | head -n 1
}

for path in /healthz /readyz; do
  health="$(curl -s "$url$path")" || fail "$path did not answer"
  [ "$health" = Healthy ] || fail "$path gave '$health', not Healthy"
done
echo "ok: /healthz and /readyz answer without the secret"

status="$(curl -s -o /dev/null -w '%{http_code}' -X POST "$url/mcp" -H 'Content-Type: application/json' --data '{}')"
[ "$status" = 401 ] || fail "a request without the secret got $status, not 401"
echo "ok: no secret gives 401"

init="$(rpc '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"smoke","version":"1"}}}')"
[ "$(jq -r '.result.serverInfo.name' <<< "$init")" = Angelia.NET ] || fail "initialize: $init"
echo "ok: initialize"

tools="$(rpc '{"jsonrpc":"2.0","id":2,"method":"tools/list"}')"
names="$(jq -r '[.result.tools[].name] | sort | join(",")' <<< "$tools")"
[ "$names" = list_channels,post,read,wait ] || fail "tools/list gave '$names'"
echo "ok: tools/list"

# The path form of v0.1 is removed: the secret in the path gets 401. The URL holds the secret, so curl gets it from
# stdin, which keeps it out of the process list.
status="$(printf 'url = "%s/mcp/%s"\n' "$url" "$secret" | curl -s -o /dev/null -w '%{http_code}' -K - -X POST \
  -H 'Content-Type: application/json' -H 'Accept: application/json, text/event-stream' \
  --data '{"jsonrpc":"2.0","id":4,"method":"tools/list"}')"
[ "$status" = 401 ] || fail "the removed path form /mcp/<secret> got $status, not 401"
echo "ok: /mcp/<secret> gives 401"

call() {
  rpc "$(jq -cn --arg name "$1" --argjson args "$2" '{jsonrpc:"2.0",id:3,method:"tools/call",params:{name:$name,arguments:$args}}')"
}

posted="$(call post "$(jq -cn --arg c "$channel" '{channel:$c,from:"smoke",body:"hello from the smoke test"}')")"
[ "$(jq -r '.result.isError // false' <<< "$posted")" = false ] || fail "post: $posted"
id="$(jq -r '.result.content[0].text | fromjson | .id' <<< "$posted")"
[[ "$id" =~ ^[0-9]+$ ]] || fail "post gave no id: $posted"
echo "ok: post"

read_result="$(call read "$(jq -cn --arg c "$channel" '{channel:$c}')")"
body="$(jq -r --argjson id "$id" '.result.content[0].text | fromjson | .messages[] | select(.id == $id) | .body' <<< "$read_result")"
[ "$body" = "hello from the smoke test" ] || fail "read: $read_result"
echo "ok: read"

echo "Smoke test passed."
