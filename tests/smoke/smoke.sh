#!/usr/bin/env bash
# Smoke test for a running Angelia.NET server, such as the container image in CI. It speaks MCP over Streamable HTTP
# with curl: initialize, tools/list, post and read, and send, inbox and ack, with the shared secret. It also checks the open health checks, that
# a request without credentials gets 401, and that the removed path form /mcp/<secret> gets 401 too. When the server
# has OAuth configured, set ANGELIA_RESOURCE to its Angelia__OAuth__Resource and ANGELIA_AUTHORITY to its
# Angelia__OAuth__Authority: the test then also checks the Protected Resource Metadata and the 401 challenge. Set
# ANGELIA_VERSION to check the version the server reports in serverInfo.
#
#   ANGELIA_URL=http://localhost:8080 ANGELIA_SECRET=<secret> [ANGELIA_RESOURCE=https://<host>/mcp ANGELIA_AUTHORITY=https://<auth host>/realms/<realm>] tests/smoke/smoke.sh
#
# Needs curl and jq. The secret is sent as a bearer header and never printed.
set -euo pipefail

url="${ANGELIA_URL:?Set ANGELIA_URL to the server, for example http://localhost:8080}"
secret="${ANGELIA_SECRET:?Set ANGELIA_SECRET to the server secret}"
resource="${ANGELIA_RESOURCE:-}"
authority="${ANGELIA_AUTHORITY:-}"
version="${ANGELIA_VERSION:-}"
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

# -w prints the final status after the headers, so a proxy's own response to CONNECT does not count.
response="$(curl -s -o /dev/null -D - -w 'status=%{http_code}' -X POST "$url/mcp" -H 'Content-Type: application/json' --data '{}' | tr -d '\r')"
status="${response##*status=}"
headers="${response%status=*}"
[ "$status" = 401 ] || fail "a request without credentials got $status, not 401"
echo "ok: no credentials give 401"

if [ -n "$resource" ]; then
  [ -n "$authority" ] || fail "ANGELIA_RESOURCE is set, so set ANGELIA_AUTHORITY too"
  # As the server derives them: no default port, no trailing slash on the path.
  origin="$(sed -E 's|^(https://[^/]+).*|\1|' <<< "$resource")"
  resource_path="$(sed -E 's|/+$||' <<< "${resource#"$origin"}")"
  origin="${origin%:443}"
  metadata_path="/.well-known/oauth-protected-resource$resource_path"
  metadata_url="$origin$metadata_path"
  challenge="$(sed -n 's/^[Ww][Ww][Ww]-[Aa]uthenticate: //p' <<< "$headers")"
  [ "$challenge" = "Bearer resource_metadata=\"$metadata_url\", scope=\"angelia\"" ] || fail "the 401 challenge is '$challenge'"
  echo "ok: the 401 challenge points to the metadata"

  for path in "$metadata_path" /.well-known/oauth-protected-resource; do
    metadata="$(curl -sS --fail-with-body "$url$path")" || fail "$path did not answer"
    expected="$(jq -cn --arg r "$resource" --arg a "$authority" \
      '{resource:$r,authorization_servers:[$a],scopes_supported:["angelia"],bearer_methods_supported:["header"]}')"
    [ "$(jq -cS . <<< "$metadata")" = "$(jq -cS . <<< "$expected")" ] || fail "$path gave $metadata"
  done
  echo "ok: the Protected Resource Metadata"
fi

init="$(rpc '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"smoke","version":"1"}}}')"
[ "$(jq -r '.result.serverInfo.name' <<< "$init")" = Angelia.NET ] || fail "initialize: $init"
if [ -n "$version" ]; then
  reported="$(jq -r '.result.serverInfo.version' <<< "$init")"
  [ "${reported%%+*}" = "$version" ] || fail "initialize reports version $reported, expected $version"
fi
echo "ok: initialize"

tools="$(rpc '{"jsonrpc":"2.0","id":2,"method":"tools/list"}')"
names="$(jq -r '[.result.tools[].name] | sort | join(",")' <<< "$tools")"
[ "$names" = ack,check_session,inbox,list_channels,list_machines,list_sessions,post,read,send,spawn_session,stop_session,wait ] || fail "tools/list gave '$names'"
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

result() { jq -c '.result.content[0].text | fromjson' <<< "$1"; }

sent="$(call send "$(jq -cn --arg t "$channel" '{to:$t,from:"smoke",body:"a direct message from the smoke test"}')")"
[ "$(jq -r '.result.isError // false' <<< "$sent")" = false ] || fail "send: $sent"
dm="$(result "$sent" | jq -r .id)"
[[ "$dm" =~ ^[0-9]+$ ]] || fail "send gave no id: $sent"
echo "ok: send"

inbox="$(result "$(call inbox "$(jq -cn --arg n "$channel" '{name:$n}')")")"
[ "$(jq -c --argjson id "$dm" '[[.messages[].id], .newest_id] == [[$id], $id]' <<< "$inbox")" = true ] || fail "inbox: $inbox"
echo "ok: inbox"

acked="$(result "$(call ack "$(jq -cn --arg n "$channel" --argjson id "$dm" '{name:$n,up_to_id:$id}')")")"
[ "$(jq -r .acked_id <<< "$acked")" = "$dm" ] || fail "ack: $acked"
inbox="$(result "$(call inbox "$(jq -cn --arg n "$channel" '{name:$n}')")")"
[ "$(jq '.messages | length' <<< "$inbox")" = 0 ] || fail "inbox after ack: $inbox"
echo "ok: ack"

echo "Smoke test passed."
