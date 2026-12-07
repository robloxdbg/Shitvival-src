# Avatar renderer and editor fixes

Renderer version: ryzontemp-20261202-v44.

The profile editor now draws the avatar through the same native client shader/sky/BRDF path as saved thumbnails. Its protected native-resource bridge exposes only renderer HTML, shaders, sky faces and BRDF data. The Three stage remains the background. Emotes use the asset Animation/ThumbnailKeyframe or curve-animation fallback instead of an arbitrary animation sample. Failed or stale avatar loads do not overwrite the current selection.

Preview exports carry separate headshot/full-body geometry and cameras, including worn accessory refinements and the default full-body pose. Shared FOV compensation preserves projected size when changing field of view; the 0.735 decomp's Graphics::RenderCamera::setProjectionPerspective uses 1/tan(fov/2). Native square previews use the same camera and lighting as saved images, avoiding the previous off-center view and full-body crop. This does not establish complete Roblox visual parity or claim all 2026 renderer code has been ported.

Accessory refinements apply to R6/R15 geometry, bounds and emitter frames. Studio attachment exports remain neutral so interactive refinements apply once. Theme inheritance uses the main site's selected theme.

The creator group-switcher API now returns only Groups.OwnerId matching the authenticated user, including an owned group with missing membership and excluding stale owner roles after transfer. Response is no-store. Creator dashboard design changes were explicitly stopped by the user; this commit does not restore removed panels or add upload buttons.

## Validation

- Main API Release build: 0 errors; existing warnings remain.
- render/test-refinements.js: R6/R15 geometry agrees with editor attachment transform; body unchanged.
- render/test-studio-emote.js: cached animation changes preview and thumbnail.
- render/test-native-preview.js: headshot/full-body preview pixels match saved output for neutral/emote poses and worn refinement, zero mean pixel error on the checked fixtures. Full-body alpha bounds remain within frame and centered. FOV projection invariant checked.
- Existing render/test-headshots.js reference thresholds unchanged.
- tools/tests/test-studio-browser.js: both editor modes/themes; actual renderer exports and native shader resources, mocked account state.
- tools/tests/test-studio-workflow.js: select emote, rotate camera, generate square final previews and save the correct local emote ID/type/settings. Account persistence is mocked, not a signed-in production test.
- tools/tests/creator-group-ownership: actual controller and EF/Npgsql, isolated database transaction rolled back. Set RYZON_TEST_DB_CONNECTION to the existing isolated ryzon_render_test database on 127.0.0.1; production DBs are rejected.

Renderer tests expect a test service at 127.0.0.1:5108 (native parity and browser tests accept RYZON_RENDER_TEST_URL). Dependencies live under render/node_modules. Set PLAYWRIGHT_BROWSERS_PATH for the host browser install.

## Deployment

Back up existing renderer and published API/site assets. Deploy render source while preserving node_modules, content, secrets, cache and output. Publish MAIN server/src/Rbx.Api using host configuration, including all updated Site assets, then restart it using AGENTS.md after owner authorization. The native-resource bridge and preview metadata require the updated API; copying static JS alone is insufficient. No new migrations are added by this commit. Never deploy the isolated temporary API or commit credentials, caches, binaries or test account state. Verify renderer health reports v44, native preview loads, saved headshot/full-body thumbnails work and the group switcher excludes unowned groups. Roll back affected components if health fails.
