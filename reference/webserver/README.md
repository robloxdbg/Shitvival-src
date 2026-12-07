# Supplied PHP webserver (porting reference only)

Source-only copy of `webserver.zip`. Nothing here is built or served; the C# API is the running server.

Left out: Apache and PHP binaries and modules, `certificats/` (CA and TLS private keys), `KeyGen/`, `CachedRBLXAssets/`,
`Images/`, `DO_NOT_SHARE/`, logs, the .bat launchers and the large fast-flag files (the ones used are in
`pages/client-settings/`). Hardcoded session tokens in the PHP are replaced with `REDACTED`.
