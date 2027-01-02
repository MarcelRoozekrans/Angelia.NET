# Changelog

## [0.4.7](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.4.6...v0.4.7) (2027-01-02)


### Features

* check the machine before every start of a session ([#97](https://github.com/MarcelRoozekrans/Angelia.NET/issues/97)) ([3761bf2](https://github.com/MarcelRoozekrans/Angelia.NET/commit/3761bf212e4ee1e770a23c584101fd6b7e29ea18)), refs [#82](https://github.com/MarcelRoozekrans/Angelia.NET/issues/82)
* start every session unattended ([#99](https://github.com/MarcelRoozekrans/Angelia.NET/issues/99)) ([79b15fb](https://github.com/MarcelRoozekrans/Angelia.NET/commit/79b15fbcc43c0972158097a396a9d1f409a27cd5)), refs [#83](https://github.com/MarcelRoozekrans/Angelia.NET/issues/83)

## [0.4.6](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.4.5...v0.4.6) (2027-01-01)


### Features

* give every session a git worktree of its own ([#91](https://github.com/MarcelRoozekrans/Angelia.NET/issues/91)) ([156bdde](https://github.com/MarcelRoozekrans/Angelia.NET/commit/156bddecfe2e82aae411014b8cdc7b3fa9e702d3)), refs [#86](https://github.com/MarcelRoozekrans/Angelia.NET/issues/86)

## [0.4.5](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.4.4...v0.4.5) (2027-01-01)


### Features

* let a hub check whether a session could start before it starts one ([#92](https://github.com/MarcelRoozekrans/Angelia.NET/issues/92)) ([e379133](https://github.com/MarcelRoozekrans/Angelia.NET/commit/e3791330ca6253c5105422832ca4ad07933f2191)), refs [#81](https://github.com/MarcelRoozekrans/Angelia.NET/issues/81)

## [0.4.4](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.4.3...v0.4.4) (2027-01-01)


### Features

* check whether a worktree for a session can be made from a folder ([#88](https://github.com/MarcelRoozekrans/Angelia.NET/issues/88)) ([4c8b769](https://github.com/MarcelRoozekrans/Angelia.NET/commit/4c8b7690d132575aa6fdaeec97213ee1de237e09)), refs [#79](https://github.com/MarcelRoozekrans/Angelia.NET/issues/79)
* check whether Claude Code is ready for a session that nobody watches ([#90](https://github.com/MarcelRoozekrans/Angelia.NET/issues/90)) ([a76b4a2](https://github.com/MarcelRoozekrans/Angelia.NET/commit/a76b4a26ba2d592ef522b37e5ad55be3d5a975e4)), refs [#80](https://github.com/MarcelRoozekrans/Angelia.NET/issues/80)


### Bug Fixes

* count only real results and keep start requests when a fetch fails halfway ([#87](https://github.com/MarcelRoozekrans/Angelia.NET/issues/87)) ([674e28a](https://github.com/MarcelRoozekrans/Angelia.NET/commit/674e28ac218241a26165938bfc6c51a1bf0c9291)), refs [#78](https://github.com/MarcelRoozekrans/Angelia.NET/issues/78)

## [0.4.3](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.4.2...v0.4.3) (2027-01-01)


### Features

* keep session status right after a restart and stop finished sessions ([#76](https://github.com/MarcelRoozekrans/Angelia.NET/issues/76)) ([9919413](https://github.com/MarcelRoozekrans/Angelia.NET/commit/99194130223351e1b83f6ba25d8958e3d527ccc4)), refs [#64](https://github.com/MarcelRoozekrans/Angelia.NET/issues/64)
* let the agent start and stop Claude Code sessions ([#74](https://github.com/MarcelRoozekrans/Angelia.NET/issues/74)) ([6a423e3](https://github.com/MarcelRoozekrans/Angelia.NET/commit/6a423e35c85491bdd4d2211bfcbb946102db804c)), refs [#63](https://github.com/MarcelRoozekrans/Angelia.NET/issues/63)
* ship the worker agent with a release ([#77](https://github.com/MarcelRoozekrans/Angelia.NET/issues/77)) ([b57991e](https://github.com/MarcelRoozekrans/Angelia.NET/commit/b57991ef5a9e3bed249a639e9cebc17e90a73948)), refs [#65](https://github.com/MarcelRoozekrans/Angelia.NET/issues/65)

## [0.4.2](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.4.1...v0.4.2) (2026-12-31)


### Features

* add spawn_session, list_sessions and stop_session ([#71](https://github.com/MarcelRoozekrans/Angelia.NET/issues/71)) ([1194cda](https://github.com/MarcelRoozekrans/Angelia.NET/commit/1194cda68d2a334c6f34ba63f9ab450887bae27c)), refs [#61](https://github.com/MarcelRoozekrans/Angelia.NET/issues/61)
* add the worker agent, which reports its machine to the server ([#73](https://github.com/MarcelRoozekrans/Angelia.NET/issues/73)) ([c91cc0e](https://github.com/MarcelRoozekrans/Angelia.NET/commit/c91cc0e172bd50046573171f540ca13d8edd9ae6)), refs [#62](https://github.com/MarcelRoozekrans/Angelia.NET/issues/62)

## [0.4.1](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.4.0...v0.4.1) (2026-12-31)


### Features

* let a machine report with its own worker key and add list_machines ([#69](https://github.com/MarcelRoozekrans/Angelia.NET/issues/69)) ([630fa2e](https://github.com/MarcelRoozekrans/Angelia.NET/commit/630fa2e4512499d68e2a2c9cdac1b5e65d910af3)), refs [#60](https://github.com/MarcelRoozekrans/Angelia.NET/issues/60)

## [0.4.0](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.3.1...v0.4.0) (2026-12-31)


### ⚠ BREAKING CHANGES

* the hook clients/claude-code/angelia-inbox.sh reads ANGELIA_INBOX_KEY and no longer ANGELIA_SECRET, and ANGELIA_SUBJECT is required. Add a key for its inbox to the server configuration before the hook is updated on a machine.

### Features

* accept inbox keys that can only read one inbox ([#54](https://github.com/MarcelRoozekrans/Angelia.NET/issues/54)) ([e2c89c4](https://github.com/MarcelRoozekrans/Angelia.NET/commit/e2c89c451a159d454450cfe40636db792fe55cfd)), refs [#47](https://github.com/MarcelRoozekrans/Angelia.NET/issues/47)
* read the inbox with an inbox key in the Claude Code hook ([#55](https://github.com/MarcelRoozekrans/Angelia.NET/issues/55)) ([0150ca5](https://github.com/MarcelRoozekrans/Angelia.NET/commit/0150ca538e693e2c29f9b7558b469cc677eb546d)), refs [#51](https://github.com/MarcelRoozekrans/Angelia.NET/issues/51)

## [0.3.1](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.3.0...v0.3.1) (2026-12-24)


### Bug Fixes

* report the release version to MCP clients ([#48](https://github.com/MarcelRoozekrans/Angelia.NET/issues/48)) ([b5c3c36](https://github.com/MarcelRoozekrans/Angelia.NET/commit/b5c3c364fb6b3d9886ccc1b7dc8f79351bc382fb))

## [0.3.0](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.2.0...v0.3.0) (2026-12-24)


### Features

* deliver direct messages to sessions that are not listening ([#44](https://github.com/MarcelRoozekrans/Angelia.NET/issues/44)) ([422e8c2](https://github.com/MarcelRoozekrans/Angelia.NET/commit/422e8c28a5cb43aec1476a819d4037690dbb1660))


### Documentation

* note that the direct messages milestone ships as 0.3.0 ([#46](https://github.com/MarcelRoozekrans/Angelia.NET/issues/46)) ([d855a4c](https://github.com/MarcelRoozekrans/Angelia.NET/commit/d855a4cb6e95758736c2a60c6af7e4f466c86cf3))

## [0.2.0](https://github.com/MarcelRoozekrans/Angelia.NET/compare/v0.1.0...v0.2.0) (2026-12-22)


### ⚠ BREAKING CHANGES

* clients that call /mcp/<secret> get 401. Use OAuth or send the secret as Authorization: Bearer <secret> on /mcp.

### Features

* accept Keycloak access tokens on /mcp next to the shared secret ([7e5d284](https://github.com/MarcelRoozekrans/Angelia.NET/commit/7e5d2844bdf8391f0b958ded7cf430a44d1a3fc6))
* remove the /mcp/&lt;secret&gt; path route and keep its redaction ([c82268e](https://github.com/MarcelRoozekrans/Angelia.NET/commit/c82268e419763c96a416cab40694c3de2e85ca54)), refs [#27](https://github.com/MarcelRoozekrans/Angelia.NET/issues/27)
* store the token subject of a post in sender_sub ([87bd211](https://github.com/MarcelRoozekrans/Angelia.NET/commit/87bd2115b18aac93ec1c12b8cca4bebb79d83e69)), refs [#28](https://github.com/MarcelRoozekrans/Angelia.NET/issues/28)

## 0.1.0 (2026-12-22)


### Features

* add /readyz with a PostgreSQL check and keep /healthz for liveness ([#21](https://github.com/MarcelRoozekrans/Angelia.NET/issues/21)) ([5e9480d](https://github.com/MarcelRoozekrans/Angelia.NET/commit/5e9480d8cd93656c56b1405a4309714ce87b4e18))
* add the list_channels tool ([#15](https://github.com/MarcelRoozekrans/Angelia.NET/issues/15)) ([c651c79](https://github.com/MarcelRoozekrans/Angelia.NET/commit/c651c7912aba9c1d8c5387774041720698c9ac66))
* add the wait long-poll tool with a per-channel wake-up ([#14](https://github.com/MarcelRoozekrans/Angelia.NET/issues/14)) ([280edde](https://github.com/MarcelRoozekrans/Angelia.NET/commit/280edde76ca26991cfbefa9154086d0b20d57cc4))
* build a Native AOT container image and smoke-test it in CI ([#18](https://github.com/MarcelRoozekrans/Angelia.NET/issues/18)) ([9de2cb5](https://github.com/MarcelRoozekrans/Angelia.NET/commit/9de2cb55e77185eb6a274e77ed924edce357fe2d))
* generate the MCP tool list into docs/contract and fail when it is stale ([#17](https://github.com/MarcelRoozekrans/Angelia.NET/issues/17)) ([143f750](https://github.com/MarcelRoozekrans/Angelia.NET/commit/143f750d249b6e0667daf38c66591b280caa994c))
* require one secret as bearer header or /mcp/&lt;secret&gt; path ([#16](https://github.com/MarcelRoozekrans/Angelia.NET/issues/16)) ([887afad](https://github.com/MarcelRoozekrans/Angelia.NET/commit/887afad874a0c407236c70804d2aa932da9f4cd6))
* scaffold Angelia.NET from za-vertical-slice with an MCP endpoint ([#11](https://github.com/MarcelRoozekrans/Angelia.NET/issues/11)) ([b0e1af8](https://github.com/MarcelRoozekrans/Angelia.NET/commit/b0e1af8d8b74b6e0942751a2bc74abd5ec3affc7))
* store messages in PostgreSQL and add the post and read tools ([#13](https://github.com/MarcelRoozekrans/Angelia.NET/issues/13)) ([0fadd96](https://github.com/MarcelRoozekrans/Angelia.NET/commit/0fadd96657dcb1de889a1edd7c9142488cfd00ce))
