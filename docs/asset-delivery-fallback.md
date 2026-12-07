# Asset delivery fallback

The shared API asset fetcher and renderer asset loader try
`https://assetdelivery.good3d.xyz/v1/asset/?id=...` after their primary delivery
attempts fail. Successful bytes use the existing cache. The API preserves version,
representation, Accept and place parameters. This covers asset bytes used by item
copying and game asset delivery; catalog metadata still uses its existing source.

Roblox session cookies remain on the primary Roblox request. The third-party
fallback receives no Roblox cookie, bearer token or bot key, including redirects.
If that service needs a Roblox session, its operator must configure its own session
on its backend. This change does not establish whether it currently has one.

Configuration:

- API: `Assets:FallbackBaseUrl` (environment `Assets__FallbackBaseUrl`).
- Renderer: `RENDER_ASSET_FALLBACK_BASE`.
- Both default to the hostname above; an empty value disables fallback.

Fallback redirects allow HTTPS on the configured host, Roblox asset delivery and
Roblox CDN subdomains. HTML challenge pages, JSON error documents, empty responses
and assets above 40 MB are rejected rather than cached.

Validation: Release API build passed. `node render/test-asset-delivery-fallback.js`
passed controlled redirect, credential isolation, gzip, size/error and configuration
cases. API unit tests are in `AssetDeliveryFallbackTests.cs`; their execution was
blocked by unavailable NuGet package restore in this session. Direct connectivity
to the third-party host was denied by the session network policy, so live upstream
behavior is unverified. No live services were restarted.

Deploy the API and renderer together using the repository's existing deployment
procedure. No schema migration or cookie file change is required.
