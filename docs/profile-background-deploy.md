# Profile background image repair

Problem: ProfileBackgrounds.FromAsset only understood a particular XML ordering. Binary RBXM backgrounds fell through to a catalog-thumbnail request. A stored equipped image was432x432; native ProfilePlatform CSS expects the original background artwork. Stretching the thumbnail would retain the wrong crop and resolution.

Changes: private renderer POST /v1/background-image resolves the ImageId IntValue with the existing XML/binary/LZ4/Zstd model parser, then uses configured authenticated asset delivery to fetch the original image bytes. Admin background import calls it. The XML-only direct resolver remains a fallback for original image delivery. The catalog-thumbnail fallback is removed: missing original image fails the import instead of storing a preview. Native profile DOM/CSS and local background IDs stay unchanged.

Deployment:
1. Preserve current main and production configs; deploy renderer/server.js plus render/src/profileBackground.js to the ACTUAL live renderer (5098), and publish the current API with ProfileBackgrounds/AvatarRender/AdminController changes. Do not deploy the stale test renderer5108 or stale local AuthController. Restart only the intended renderer/API using the authorized host deployment process.
2. Back up existing background model/image files before refreshing them. In the existing admin Background Copy operation, re-enter the ORIGINAL Roblox background asset IDs for affected imported backgrounds. The existing operation finds the same SourceAssetId/catalog item and calls StoreBackground again, preserving its local item ID and equipped references. Leave equipUserId unset to avoid changing anyone's selection. Do not reimport synthetic local ImageIds or catalog IDs as Roblox source IDs. No automatic bulk DB writes were performed.
3. Confirm delivered background image dimensions are the original widescreen dimensions rather than a catalog preview. Reload an equipped profile in an authenticated browser, verify background spans the native profile banner, avatar overlay remains correct, and 2D/3D toggle still behaves normally. Native UI and all accounts/themes need production verification. Existing cached image responses may require reload/cache expiry after refresh.

Checks: node render/test-profile-background.js passes original-byte and2560x1440 preservation for XML, binary andLZ4 models,64-bitImageId, missing/invalid IDs/assets and no thumbnail substitution. Main API Release build passes with12 existing warnings. No live API/renderer restart or existing image refresh performed in this session.

Roblox background reference: https://create.roblox.com/docs/avatar/backgrounds/specifications
