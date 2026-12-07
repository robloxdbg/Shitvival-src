# Rendering service (2025 Roblox avatars)

A separate process (`node server.js`, 127.0.0.1:5098) that builds real Roblox avatars from real Roblox assets and Roblox's
own 2025 client content, and outputs **Roblox's avatar-3d thumbnail format**. Roblox's original `Thumbnails3d` web bundle
displays that format interactively on the site. The same files are drawn to 2D PNG thumbnails in headless Chromium.
The website backend (ASP.NET, `Site/AvatarRender.cs`) calls this service; ordinary API traffic never touches it.

## Phase 1: how Rokori renders (investigated 2026-11-26, read-only, with the owner's own Rokori session)

Confirmed from Rokori's network traffic and files (samples in `research/rendering/rokori3d/`):

- **The 3D viewer is Roblox's own `Thumbnails3d` bundle**, served unchanged. `/v1/users/avatar-3d?userId=` returns
  `{state:"Completed", imageUrl:"/thumbs/3d/<id>/avatar", version:"TN3"}`.
- **The manifest is Roblox's avatar-3d format**: `{camera:{position,direction,fov}, aabb:{min,max}, mtl, obj, textures[]}`.
  Rokori's own script rewrites Roblox's computed file host `tN.rbxcdn.com/<hash>` to `/thumbs/3d/...`.
- **The OBJ/MTL carry the fingerprints of Roblox's exporter**:
  - `g Head1`/`RightArm1` groups and `usemtl ...Mtl` material names;
  - `v x y z 1 1 1 1` vertices and `vt` = (u, 1-v);
  - a `Material Color` comment line in the MTL;
  - `Ka`/`Kd`/`Ks = 0.2*Kd`, `d 1`, `Ns 0`;
  - `map_Ka`/`map_Kd`/`map_d` texture lines;
  - `rbx_alphamode transparent` on decals.
- **The R6 body geometry is byte-for-byte Roblox's 2025 client content**. The 42-vertex/44-triangle limb meshes in
  `content/avatar/meshes/*.mesh` have UVs identical to Rokori's OBJ after (u, 1−v).
- **The clothing texture is Roblox's 1024×512 R6 composite atlas**, with the same layout the client's
  `content/avatar/compositing/Composit*.mesh` produce.

Inferred, not proven:
- Rokori runs its own builder that uses Roblox's client content (it renders Rokori-made clothing Roblox never saw).
- We could not see whether that builder is a Studio/RCC process or custom code. Its output format and content are
  Roblox's, which is what this service reproduces.

## Phase 3: the real 2025 client

- **Build used**: Studio `version-c98e1b5b4dd94b96` (0.679.0.6790761, 2025-06-24), from Roblox's public deploy CDN
  (`setup.rbxcdn.com`).
- **Fetching it**: `tools/fetch-client-content.sh` downloads its `content-avatar`, `content-textures2/3` and model
  packages into `content/` (git-ignored, not redistributed).
- **What it contains**:
  - the R6 rig (`character.rbxm`, XML) and the R15 rig (`characterR15.rbxm`);
  - R6 limb meshes, `heads/head.mesh` and the default face (`textures2/face.png`);
  - the compositing meshes and the dynamic-head defaults.
- **What is not used**: the Studio executable itself is not run. No RCCService is involved.
- **2022 Studio RAR**: not received (no RAR among the uploads).

## Pipeline

| Step | File |
|---|---|
| Asset download and cache (Roblox asset delivery, by asset id) | `src/assets.js` |
| Binary and XML model parsing (`.rbxm`/`.rbxmx`) | `src/rbxm.js`, `src/rbxmx.js` |
| Mesh parsing, versions 1.00 to 6.00 (7.00/Draco: TODO) | `src/mesh.js` |
| R6 composite atlas, drawn with Roblox's composit meshes (positions = atlas px with Y up; Z = layer order) | `src/compositor.js` |
| R6 assembly (rig, body colours, head and face, accessories, gear) | `src/avatar.js` |
| Writing Roblox's avatar-3d files, named by md5 | `src/export3d.js` |
| 2D thumbnails | `src/render2d.html` |

Asset download details: an optional alt-account session (`RBX_COOKIE_FILE`) is sent only to `assetdelivery.roblox.com`,
for non-public assets.

Assembly details (`src/avatar.js`):
- **Pose and frame**: as in Roblox's 2025 exports, the character faces −Z with the torso centre at (0, 103.01, 0) and feet at y = 100.01.
- **Accessories** go to the matching body attachment, or to the legacy hat weld `Head * (0, 0.5, 0) * AttachmentPoint⁻¹`.
- **Gear**: R6 `toolnone` arm pose and the classic `RightGrip`.

Viewer facts that the output depends on (read from the 2025 `Thumbnails3d` bundle):
- **Texture blending**: its shader is `diffuse = mix(Kd, tex.rgb, tex.a)`. That is why the atlas is transparent where
  skin shows, and why each body part's `Kd` is its body colour. Decals use the head colour as `Kd`, because this
  viewer ignores `map_d` and `rbx_alphamode`.
- **Camera**: it sits at `camera.position` and looks toward `position − direction`. The viewer then auto-rotates, as
  on Roblox.

## Site integration

- **Endpoints**: `/_h/thumbnails/v1/users/avatar-3d`, `users/avatar`, `avatar-headshot` and `avatar-bust`, and the batch
  types `Avatar`/`AvatarHeadShot`/`AvatarBust`, all go through this service. Files are served at `/thumbs/3d/<hash>`.
- **Viewer rewrite**: `SiteRewrite` turns `"https://t".concat((t%8).toString(),".rbxcdn.com/")` into `"/thumbs/3d/"`.
- **Avatar state**: the `user_avatars` and `user_worn_items` tables.
- **Catalog source**: catalog items carry `SourceAssetId`, the Roblox asset their content is copied from through asset
  delivery.
- **Operator commands**: `--copy-roblox-asset`, `--set-avatar` and `--wear`.

## Speed

Measured on this container (swiftshader, CPU only), uncached renders:

| Step | Before | Now |
|---|---|---|
| 3D build + export (R6, hat + shirt + pants) | 150-220 ms | ~70 ms |
| 2D thumbnail (352 px full body / 150 px headshot) | ~280 ms each | ~100-150 ms |
| Avatar edit -> 3D files + 352 + 150 + 48 px thumbnails, all ready | n/a | ~200 ms |
| Anything already rendered (content-hashed results) | 2 ms | 2 ms |

How:
- **Warm page pool.** `server.js` keeps `RENDER_POOL` (default 3) pages with `render2d.html` loaded, so three.js, the shaders and the WebGL context are ready. Each thumbnail is one `window.render2d(query)` call, and the PNG comes straight from the canvas. Pages and the browser are replaced if they die, and the pool is warmed at start-up.
- **Rasteriser.** `src/image.js drawTri` hoists vertex reads and inlines the bilinear sampler. The arithmetic is unchanged and the atlas output is byte-identical.
- **PNG encoding.** One fixed filter with fast deflate. The pixels are identical; the files are slightly larger.
- **Memory caches.** `src/avatar.js` keeps decoded images and parsed meshes (LRU, 256 each). Callers get a copy of the image pixels.
- **Output unchanged.** Verified: pool path vs the old page-per-render screenshot path gives 0 differing channels for both the full body and the headshot.

## R15 (src/r15.js)

Measured against Roblox's own R15 avatar-3d export of the owner's alt (Man body, Stevie dynamic head, Pal Hair, classic
shirt and pants; imported with `tools/import-roblox-3d.js`, manifest `5fa04c62…`).

- **Rig:** the client's `avatar/characterR15.rbxm` is the default body.
  - Body-part packages (asset types 27–31) replace its MeshParts. The `R15ArtistIntent` folder is used, with `R15Fixed` as a fallback.
  - Joints come from rig attachments: `part1 = part0 * att0 * att1⁻¹`. This covers the root, waist, neck, shoulders, elbows, wrists, hips, knees and ankles.
  - The model is lifted so its lowest vertex sits at y = 100.01.
- **Result:** all 14 body parts match Roblox's export exactly, with the same vertex counts and bounds within 0.000 studs.
- **Groups:** accessories come first, as `Handle` groups that each keep their own texture. Then the `Player` groups in Roblox's order: Head, right hand, right lower arm, right upper arm, the left arm the same way, lower torso, upper torso, left foot, left lower leg, left upper leg, then the right leg the same way.
- **Atlas (916×568):** each canvas is filled with the part's body colour, then pants, then shirt. A t-shirt goes on the shirt template's torso front.

  | Canvas | Position (x, y) | Size | Drawn with |
  |---|---|---|---|
  | Torso | 0, 0 | 388×272 | `R15CompositTorsoBase` |
  | Left arm | 388, 0 | 264×284 | `R15CompositLeftArmBase` |
  | Right arm | 652, 0 | 264×284 | `R15CompositRightArmBase` |
  | Left leg | 388, 284 | 264×284 | the left-arm mesh on the pants template |
  | Right leg | 652, 284 | 264×284 | the right-arm mesh on the pants template |
  | Head texture | 132, 272 | 256×296 | the face, or a dynamic head's texture, over the head colour |

  Body mesh UVs (v down) span their canvas.

**Known gaps:**
- **Dynamic head mesh:** asset delivery serves dynamic heads as their R6 SpecialMesh (1273 vertices). Roblox's R15 export uses another variant (1420 vertices), about 4% smaller.
- **Hair detail:** Roblox exports a lower level of detail for some accessories (Pal Hair: 1342 vertices versus our level-0 4686).
- **Camera:** about 0.1 stud off. Roblox's vertical extents for this avatar solve to 100.02 – 105.393, against our part boxes' 100.01 – 105.258. Their hair box appears to be about 1.27 tall, probably from R15 accessory scaling, which is not reproduced.
- **Not implemented:** body scales (height, width, head, proportion, body type), layered clothing, and package-supplied body textures.

## Accuracy status (compared against Roblox's own renders in `research/rendering/refs/`)

Done for R6 and verified visually against real renders of users 23 and 156:
- body colours and the classic shirt, pants and T-shirt composite;
- the classic head and face;
- hats via attachments, and gear with the tool pose.

The 2D camera is being hillclimbed using silhouette overlap with the real PNGs (`tools/tune2d.js`).

Not done yet:
- R15: rig, scaling, body parts, dynamic heads and layered clothing with cage deformation. R15 avatars are currently
  drawn on the R6 rig.
- R6 CharacterMesh packages, and their base textures through `Composit*Base.mesh`.
- Mesh version 7 (Draco).
- Asset and catalog-item previews.
- Animation poses beyond the gear pose.

## Lighting (from the 0.712 client)

- **Scene**: Roblox's thumbnailer sets Lighting with `Thumbnailing/LightUtility.SetupSunlightWithJsonConfig`. The 0.712
  client's bytecode carries the same defaults as the 2025 source in `content/`: Ambient 124,124,124, Brightness 1,
  ColorShift_Top 94,100,172, ColorShift_Bottom 108,94,66, ClockTime 9.5, GeographicLatitude 330, GlobalShadows on.
- **Shading (render2d.html, superseded by native/)**: the formula ported into `render2d.html` was read from the pack's
  Glass/Forcefield programs, not the part shader (found once `src/shaderpack.js` could name every program), so it is an
  approximation. `CB0[n]` maps onto the `Globals` struct each program declares (13 Ambient, 15 Lamp0Color, 16 Lamp0Dir,
  17 Lamp1Color).
- **Fitted**: the engine computes Lamp0/Lamp1/Ambient from the Lighting properties in C++, so those intensities, the sun
  direction and the spec byte are fitted (`tools/tune2d.js`).
- **Score**: `node tools/score-refs.js` renders `refs/u<id>.json` through the running service and scores it against
  Roblox's own PNGs.

  | Shot | Old gamma formula | Engine formula |
  |---|---|---|
  | Full body | 0.9613 | 0.9628 |
  | Headshot | 0.9360 | 0.9401 |

  Colour improved on all six cases.
- **Known gaps**:
  - Self-shadowing (GlobalShadows) is not drawn.
  - Dynamic heads use asset delivery's SpecialMesh, which has the smile baked in. Roblox's full-body shot plays the
    mood's FACS pose (user 1 shows a flat mouth).
  - R15 full-body silhouette is at 0.87 IoU.
  - `tools/tune2d.js` scores headshots about 0.1 lower than the service. It builds the full avatar (gear and idle
    included) and reads back a screenshot, so compare headshot changes with `score-refs.js`.

## Native renderer (native/native.html, /native)

Draws with the 0.712 client's own shader programs, compiled unchanged (only `#version 150` becomes WebGL2's
`#version 300 es` plus precision lines). `src/shaderpack.js` reads `shaders_glsl3.pack`: 358 programs, 4766 variants keyed
by fast-flag/feature masks (`0x10000000` = supportsHQ, `0x20000000` = supportsSHQ).
- **Programs**: textured meshes use `DefaultUnifiedFlatOpaqueVS/FS` (SHQ). That is the engine's full PBR path: ambient
  cube, sun with shadow map, light grid, prefiltered environment, GGX specular with the client's `brdfLUT.dds`, then
  `sqrt(colour * Exposure)` and Roblox's own dither.
- **Reimplemented (engine C++)**: vertex packing, the `CB0` Globals and the textures the programs sample. Vertex packing
  is world-space POSITION, NORMAL bytes `(n+1)*127`, COLOR0 tint, and COLOR1 material bytes (y roughness, z
  reflectance).
- **Environment**: the client's default skybox (`PlatformContent/pc/textures/sky/sky512_*`, `indoor512_*`).
- **Fitted** (`tools/native-fit.js`, users 156, 23, 261, 2, 48), one light set per shot type:
  - Full body: Ambient 1.3x `(124/255)^2`, Lamp0 white at Brightness 1, Lamp1 1.5x ColorShift_Bottom^2, roughness byte 20.
  - Headshot: Ambient 1.35x, Lamp1 5.5x, roughness byte 220, a different sun direction.
  - The sky reflection tint fits to 0 (box-filtered mips; `SpecularConvFS` is the real prefilter).
- **Posed R15** is drawn at the export camera with no dolly (the old renderer needed 1.056).
- **Fixed**: creating a texture used to bind it on the active unit, which silently replaced the BRDF table and produced
  NaN black patches. Textures are now created on a scratch unit. Every fit before this fix was against a broken BRDF.
- **Suite** (`node tools/native-suite.js`, 9 users) against the old renderer (`tools/score-refs.js`):

  | Shot | Native | Old renderer |
  |---|---|---|
  | Full body | 0.9411 | 0.9226 |
  | Headshot | 0.9062 | 0.9143 |

  - R6 is about 0.99.
  - Biggest gaps: user 3 (R15 pose 0.82 IoU), user 1848960 (gear Sparkles not drawn yet) and headshot lighting.
    Roblox likely adds LightUtility's 3-point key/fill spot lights, which reach the programs through the light grid.
- **Not done yet**:
  - Particles.
  - R15 thumbnail pose and camera.
  - Headshot lighting.
  - Per-material bytes and the shadow map.
  - `SpecularConvFS` prefilter and `TexComp*` compositing.
  - Layered clothing and dynamic-head FACS.
  - An item/gear suite and the interactive viewer.
- **Site integration** (`server.js` `build2d`): full-body avatar shots use `/native`. That covers the production path
  (`tools/score-refs.js`): full body 0.9226 -> 0.9371. Headshots (render2d still scores higher), items and shots with
  particle effects stay on `render2d.html`. `RENDER_NATIVE=0` turns it off.
- **Rendering a non-Roblox platform's avatars** (e.g. Okakii): set `RENDER_ASSET_BASE` to that host (assets come from
  `${base}/asset/?id=<id>`), `RENDER_ASSET_BOTAUTH` to its bot-auth header, and `RENDER_CACHE` to a per-host cache dir.
  Feed `/v1/avatar-2d` a description whose `assets[].assetType.id` is looked up from the host (Okakii: `marketplace/productinfo`).
  The rig/body meshes and compositing stay Roblox client content; only the worn assets come from the other host.
- **Render host setup**:
  - Run `render/tools/fetch-native-client.sh` once. It fetches the 0.712 shader pack, BRDF table and sky into
    `render/content/native-0712` (git-ignored); set `PYTHON=python` where there is no `python3`.
  - Chromium runs with `--use-angle=swiftshader`. The legacy `--use-gl=swiftshader` loses the WebGL context compiling
    these programs.
