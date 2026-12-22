# Changelog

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
