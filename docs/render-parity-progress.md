# R6 rendering investigation, 2026-12-04

This is incremental progress, not a claim of1:1 rendering or a production deployment.

## Native evidence without IDA

The existing0.735 Mac Studio C exports in Downloads/0.735-full were compared with the supplied RobloxStudioSymbols2026.i64. tools/extract-native-render-reference.py uses installed pyidbutil and Capstone to validate exact symbols and extract four bounded functions: RenderCamera::setProjectionPerspective (two overloads), LightingParameters::setTime and FastClusterMeshGenerator::createMaterialFlags. Generated evidence/annotated assembly is local under ryzontemp/reference/native-render-0735-verified, not committed. This is symbol-backed disassembly, not a full new decompilation of Studio or the Windows player. The existing C exports are the decompilation reference. Mac Studio0.735 and Windows player0.712 are different builds.

Perspective evidence confirms half-FOV tangent and aspect scaling; no unsupported projection change was made. Existing geometry export hashes for R6 refs156/23/261 match the live renderer. Offsetfinder.com was unavailable through the web tool. Client Tracker was consulted; its scripts/assets are references, not proof of website RCC behavior.

## Actual endpoint baseline

render/tools/compare-render-endpoint.js calls /v1/avatar-2d, downloads its actual result and compares saved Roblox PNGs. This avoids the old native-shot path, which independently reconstructs a shot and can miss the service's explicit camera or read head-box files from a different output directory.

Rig is R6 for all three saved fixtures. These are saved references, not newly captured live Roblox avatars. Silhouette IoU uses alpha>128; colour is normalized mean absolute RGB similarity on overlapping opaque pixels. Neither alone means exact pixels.

| Reference user | Headshot IoU | Headshot colour | Body IoU | Body colour |
|---|---:|---:|---:|---:|
|156|0.95996|0.88130|0.99676|0.99146|
|23|0.93807|0.89953|0.99619|0.98519|
|261|0.96236|0.91924|0.99580|0.98129|

Headshots are the larger error on these fixtures. An experiment substituting body lighting or Lua preset ambient/bottom colours made headshot scores worse; these settings were NOT adopted. The native shader inputs still use empirically fitted lighting. Scene-level point lighting/shadows, material flags and web-thumbnail versus UA camera presets need further verification.

## Fixed R6 head parameter loss

R6 head loading previously entered the SpecialMesh branch only when MeshId was nonempty. A built-in Head (MeshType0) could therefore lose its authored Scale, Offset and attachment overrides. File-head VertexColor was also ignored. New src/legacyHead.js resolves the client's shipped heads/head.mesh for built-in Head meshes or the supplied file mesh, retains mesh parameters, and applies the existing tint helper. The default no-head-asset path remains unchanged. Unsupported primitive types (e.g. Brick) and full dynamic-head behavior are NOT solved by this change.

Tests:
- node render/test-legacy-head.js
- node render/test-r6-head-assembly.js (actual assembly with an in-memory XML head asset, authored transform and tint; unchanged other body geometry)
- all three existing reference exports retain their exact manifest hashes
- isolated candidate renderer5111 produces identical pixels/scores to live5098 for the six existing R6 baseline shots

Renderer cache version is bumped to ryzontemp-20261204-v45-r6-heads, so deployment does not silently reuse pre-fix cached exports. Publish matching render/server.js, src/avatar.js and src/legacyHead.js together. Preserve current shaders/content/cache/secrets and concurrent catalog-camera changes. Live renderer was not restarted. Main API does not need source changes for this fix; its own thumbnail URL caches may require the existing redraw operation after renderer deployment.

## Reproduce

Baseline against live renderer:
  node render/tools/compare-render-endpoint.js

Against a separate candidate renderer, set RENDER_COMPARE_URL and RENDER_COMPARE_OUTPUT. The script defaults to refs156/23/261; RENDER_COMPARE_IDS selects other saved fixtures.

No account avatar changes, cookie-based outfit switching, live DB writes, API restart or main-renderer restart were performed. The older tools/alt-headshots.js changes an external account; do not run it as if it were read-only. Existing local screenshots and scores: test-results/render-parity.


## Native scale and vertex packing follow-up

The symbol extractor now also reads Graphics::getMeshScale, Graphics::getExtra and MaterialGenerator::roughnessToAmplitude, with scalar/vector constants. This caught an error in v45: retaining a built-in Head's raw SpecialMesh.Scale is insufficient. The native Head branch computes radial=min(Size.X*Scale.X, Size.Z*Scale.Z)*0.8 and vertical=Size.Y*Scale.Y*0.8. Its returned X/Z radial scales match. The shipped [2,1,1] Head with [1.25,1.25,1.25] mesh scale must resolve to [1,1,1]. v46 implements this normalization only for built-in Head meshes; file meshes retain authored scale. Tests compare an explicit default-head asset against the real default avatar geometry, plus an asymmetric authored head and unchanged body parts.

Native GeometryGenerator::addFileMesh also rounds each transformed normal component to an unsigned byte using trunc(normal*127+127.5), with float32 intermediates. The native shader path now matches this packing rather than feeding fractional byte values; normalPacking=legacy remains a local diagnostic switch. The same packing formula is present in the supplied 2020 GeometryGenerator reference. This makes tiny shading differences, not a large visual improvement.

Important material finding: the shader receives an amplitude, NOT the raw material roughness byte. In 0.735 the conversion is 18/(pi*((roughness+1)/256)^2), capped by RenderClampRoughnessMax*0.01; getExtra then rounds/clamps it to [1,255]. Plastic roughness153 is approximately amplitude16, SmoothPlastic60 approximately101. Raw-byte sweeps are not valid native material comparisons. Converted-value sweeps still give mixed results across references, so no global roughness or lighting change was adopted. Per-surface material flags, overrides, actual scene lighting and build-version differences remain unresolved.

Validation: both head tests pass. Actual /v1/avatar-2d comparisons on isolated port5111 pass for twelve available shots: R6 users156/23/261 and R15 users1/2/48, headshot and body. All silhouette IoUs are unchanged; color similarity changes are <=0.000052. R15 fixtures3/16/1848960 currently fail with explicit ASSET_UNAVAILABLE errors; the comparison tool records these and continues, returning failure status rather than inventing a render. These missing assets are not evidence of shading parity.

Cache version: ryzontemp-20261204-v46-native-head-scale. Live5098 has not been restarted. Candidate scores/images: test-results/render-parity/v46. The comparison material tool is an experiment, not production material policy. Remaining headshot camera/lighting mismatch is visible and 1:1 parity is not achieved.


## Recovered lighting tables and camera experiments

Further symbol extraction recovers Graphics::applyColorShift and the actual sun/ambient spline timing arrays. The supplied C export's suspicious 1.6013534e-33 literal is wrong: assembly at0x1051e816c reads float0.33329999446868896. The sun-color initializer has two runtime white*0.75 entries; the daytime plateau spans23400..63000 seconds (06:30..17:30). Native tables/assembly are saved locally, while tools/native-lighting-reference.js reproduces the verified color-shift arithmetic with float32 intermediates. This is a reference calculation, not a new active scene preset. Its tests cover source plateau/boundary values and lighting invariants.

Using those CPU color inputs with Lua LightUtility defaults produces lower headshot scores on all three available R6 references, so it was rejected as a production preset. Correct native math does not prove the website job uses those Lua defaults. Also, Client Tracker search finds AddDefaultPointLightRelativeTo defined in LightUtility but does not reveal a caller; its existence alone is insufficient evidence that every website thumbnail needs that point light.

compare-headshot-cameras.js compares current framing, Lua margin1.3, mesh-center framing, native part bounds and perspective fits. Margin1.3 raises R6 cap156 silhouette IoU0.95996->0.98517 and crown2610.96236->0.97337, but lowers hood23 and all available R15 references. A perspective fit with1.2 margin improves available R15 silhouettes (user1to0.97655; users2/48to0.99780), but worsens R6. These mixed results are diagnostic only; no global/per-user camera tweak was adopted. Camera experiment screenshots/scores are under test-results/render-parity/camera-experiment. Native Camera::getFocusingFrame was located at0x104e0ce72 in v8datamodel/Camera.c; it has sphere-based, FFlag-dependent framing and is not by itself proof of the current website headshot camera.


## Experimental native CPU light grid

src/lightGrid.js implements an isolated, unoccluded point-light grid from LightGridCPU::lightingUpdatePointLightSIMD<false> (0x105120c2c), lightingBlurAndEncode (0x105122bf0) and LightObject::initLocalLightData (0x10512fcc2). Verified constants: 4-stud voxels, inner-radius ratio0.71, attenuation constant1.35 in voxel units, 3x3x3 blur, RGBM range120, alpha floor ceil(12.75)=13 and encode multiplier541.875. The prototype uses ordinary division rather than SSE's approximate reciprocal, and does not claim bit-identical SIMD accumulation or shadow masks/occupancy. Color channels are quantized and squared before accumulation.

native.html can consume a prepared grid through the optional second renderNative(query, scene) argument. No website/API scene policy enables it. Default renders retain their existing behavior; this is a foundation for testing native local lighting, not an automatic point-light addition to all avatars.

Tests: test-light-grid.js passes attenuation plateau/range cutoff, monotonic falloff, RGBM extremes/quantization and grid channel isolation. tools/test-native-light-grid.js passes in Chromium with the actual shader pack: empty-grid pixels exactly equal baseline, nonempty grid brightens13375/13432 opaque pixels without changing alpha, and the following baseline render is identical (no state leak). Images are local under test-results/render-parity/light-grid.

tools/compare-headshot-light-grid.js evaluates a hypothetical LightUtility default point light, both with fitted and reconstructed native colors. It worsens all six available R6/R15 headshot scores and was NOT enabled. This test does not establish the website's actual light placement, strength or shadow configuration. Shadowed point lights remain unimplemented. Native directional shadow-camera evidence has also been extracted; active shadow-map rendering is still missing.


## Native draw resource cleanup

Native drawGroup previously allocated a new diffuse texture and vertex buffers for every material group without deleting them. Long-lived pooled browser pages accumulated transient GPU objects. The draw now releases those objects in finally blocks after submission. The Chromium integration test instruments WebGL creation/deletion and confirms live buffer/texture counts return to their initialized baseline, with identical default pixels against the saved v46 headshot and no grid state leak. Cache versionv47-native-resource-cleanup separates the next deployed render generation. This fix is source-only until deployment; live5098 has not been restarted.

An additional framing-fit diagnostic searches small camera distance/height changes using silhouette IoU only, to separate framing error from lighting error. Its per-reference best parameters must NOT be turned into per-user production overrides.


## R6 framing now accounts for depth (v48)

After the rejected global zoom experiments, a single bounding-sphere rule improves all three available R6 headshots. siteHeadshot now accepts a rig argument and, for R6 only, uses the mesh AABB's full3D diagonal/2 divided by sin(FOV/2), with a calibrated0.8 site margin. The sphere fit follows Camera::getFocusingFrame's geometric approach; **the0.8 margin and retained vertical target are calibrated, not recovered website configuration**. No per-user or per-item overrides are used. R15 framing retains its previous path.

Actual endpoint results (v46 -> v48):

| R6 reference | Headshot silhouette IoU | Combined score |
|---|---|---|
|156|0.95996 ->0.98559|0.92061 ->0.94724|
|23|0.93807 ->0.97436|0.91878 ->0.92473|
|261|0.96236 ->0.98267|0.94080 ->0.96359|

The hood23 overlap color metric decreases0.89950->0.87510 even though its silhouette/combined score improve; this is not claimed to fix its lighting. All six body images and three R15 headshots are pixel-identical to v46, verified on decoded PNG bytes. Source/default-head assembly tests, the GPU resource/grid integration test and the native extractor all pass. Artifacts: test-results/render-parity/v48. Live5098 remains unchanged. Current deployable renderer cache version is ryzontemp-20261204-v48-r6-headshot-depth, superseding the interim v47 designation above.


## Native Head cap-preserving deformation (v49)

Further assembly/source tracing corrects v46's remaining nonuniform-Head error. Graphics::getMeshScale gives the normalized radial/vertical scales, but GeometryGenerator::addFileMesh's Head branch does NOT then apply ordinary anisotropic scaling. It multiplies X/Y/Z by the radial scale and adds sign(originalY)*(vertical-radial)*0.625 to Y, leaving the source cap normals unchanged before the world rotation. src/legacyHead.js now ports this deformation with float32 intermediates, retaining authored offsets, UVs and immutable cached source meshes. File-head meshes retain their previous path.

Tests now verify an asymmetric Head against that native deformation, preserved normals and offsets, and the explicit shipped default-head asset against the ordinary default avatar. Both tests pass. All twelve available reference images remain unchanged from v48; this fix targets authored nonuniform built-in heads absent from those saved examples. Cache version is ryzontemp-20261204-v49-native-head-stretch.

The symbol extractor also resolves isBigHead's incorrectly decompiled comparison: the actual threshold is2.0 for (Size.Y*Scale.Y)/length((Size*Scale).XZ), not0.0. The native engine switches extreme elongated heads to a procedural cylinder branch at that threshold. That separate branch is not implemented here and should not be claimed as solved. Ordinary/default heads do not take it.

Additional ambient and sun-direction sweeps after v48 give mixed per-reference results; neither was promoted into active lighting defaults. Remaining camera, material, self-shadowing and actual website scene-setting differences still prevent a1:1 claim. Current candidate runs on port5111; live5098 has not been restarted.
