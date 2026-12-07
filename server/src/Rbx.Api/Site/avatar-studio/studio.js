// Avatar studio: the desktop app's Accessory Adjustment and Edit Profile Picture screens on the web.
// The stage is the client's AvatarSceneNew (baked by render/tools/bake-avatar-scene.js); the avatar is the renderer's
// export with every accessory at its default fit (/avatar-studio/api/state), refined live in the browser with the same
// math the renderer uses (render/src/avatar.js refine): world' = refine(meta) * S * base^-1 * world.
import * as THREE from 'three';
import { OBJLoader } from '/avatar-studio/OBJLoader.js';
import { MTLLoader } from '/avatar-studio/MTLLoader.js';

const root = document.documentElement;
const DEG = Math.PI / 180;
const MODE = root.dataset.mode, THEME = root.dataset.theme;
const $ = id => document.getElementById(id);
const params = new URLSearchParams(location.search);

// ---------- stage lighting: the desktop app's own values (LuaApp BackgroundSceneManager, client 0.749) ----------
// Lighting preset (EnabledAXUpdatedBackgroundSceneSettings): Brightness 2, ClockTime 11, GeographicLatitude 24,
// ColorShift_Top (94,100,172), ColorShift_Bottom (108,94,66), OutdoorAmbient 0. Per-theme sceneOverrides: Ambient
// (AmbientLightColor), fog, the stage's texture colours and the CharacterSpotLight brightness. The side spotlights keep
// AvatarSceneNew's own settings. K_* turn Roblox's light units into three.js ones (fitted once to AvatarEditor*.png).
const rgb = (r, g, b) => new THREE.Color().setRGB(r / 255, g / 255, b / 255, THREE.SRGBColorSpace);
const LIGHTING = { brightness: 2, clockTime: 11, latitude: 24, colorShiftTop: rgb(94, 100, 172), colorShiftBottom: rgb(108, 94, 66), outdoorAmbient: rgb(0, 0, 0) };
const OVERRIDES = {
  dark: { sky: rgb(62, 64, 66), background: rgb(24, 26, 29), ambient: rgb(180, 180, 180), envDiffuse: 1, fogColor: rgb(55, 56, 59), fogStart: 20, fogEnd: 92, blocks: rgb(100, 101, 108), floor: rgb(83, 80, 82), spot: 12 },
  light: { sky: rgb(255, 255, 255), background: rgb(202, 202, 202), ambient: rgb(130, 130, 130), envDiffuse: 0.2, fogColor: rgb(213, 213, 213), fogStart: 30, fogEnd: 92, blocks: rgb(222, 222, 222), floor: rgb(213, 213, 213), spot: 6 },
};
const ov = OVERRIDES[THEME] || OVERRIDES.dark;
let [K_AMBIENT, K_SUN, K_SHIFT, K_SPOT, K_ENV] = [0.926, 1.893, 0.597, 52.065, 4.959];
if (params.get('k')) [K_AMBIENT, K_SUN, K_SHIFT, K_SPOT, K_ENV] = params.get('k').split(',').map(Number);
/** Roblox's sun: hour angle from ClockTime, tilted by GeographicLatitude (noon at latitude 0 is straight up). */
function sunDirection(clock, latitude) {
  const h = (clock - 12) / 24 * Math.PI * 2, lat = latitude * DEG;
  return new THREE.Vector3(-Math.sin(h), Math.cos(h) * Math.cos(lat), Math.cos(h) * Math.sin(lat)).normalize();
}

// ---------- CFrame helpers ----------
const cfm = c => new THREE.Matrix4().set(c.r[0], c.r[1], c.r[2], c.p[0], c.r[3], c.r[4], c.r[5], c.p[1], c.r[6], c.r[7], c.r[8], c.p[2], 0, 0, 0, 1);
function refineMatrix(acc, meta) {
  const P = meta?.position || {}, R = meta?.rotation || {}, S = meta?.scale || {};
  const s = [S.X ?? 1, S.Y ?? 1, S.Z ?? 1];
  const local = cfm({ p: acc.attach.p.map((v, i) => v * s[i]), r: acc.attach.r });
  const adjust = new THREE.Matrix4().makeTranslation(P.X || 0, P.Y || 0, P.Z || 0)
    .multiply(new THREE.Matrix4().makeRotationX((R.X || 0) * DEG))
    .multiply(new THREE.Matrix4().makeRotationY((R.Y || 0) * DEG))
    .multiply(new THREE.Matrix4().makeRotationZ((R.Z || 0) * DEG));
  return cfm(acc.attachWorld).multiply(adjust).multiply(local.invert())
    .multiply(new THREE.Matrix4().makeScale(s[0], s[1], s[2])).multiply(cfm(acc.base).invert());
}

// ---------- networking ----------
let csrf = window.__studio?.csrf || '';
async function api(url, opts = {}) {
  const go = () => fetch(url, { credentials: 'include', ...opts, headers: { 'content-type': 'application/json', 'x-csrf-token': csrf, ...(opts.headers || {}) } });
  let res = await go();
  if (res.status === 403 && res.headers.get('x-csrf-token')) { csrf = res.headers.get('x-csrf-token'); res = await go(); }
  if (!res.ok) throw new Error((await res.json().catch(() => null))?.errors?.[0]?.message || 'Request failed (' + res.status + ')');
  return res.status === 204 ? null : res.json().catch(() => null);
}
async function thumbs(ids) {
  if (!ids.length) return {};
  const r = await api('/_h/thumbnails/v1/assets?assetIds=' + ids.join(',') + '&returnPolicy=PlaceHolder&size=150x150&format=Png&isCircular=false').catch(() => null);
  return Object.fromEntries((r?.data || []).map(d => [d.targetId, d.imageUrl]));
}

// ---------- stage ----------
const canvas = $('stage');
const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, preserveDrawingBuffer: params.has('cam') });
renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
renderer.outputColorSpace = THREE.SRGBColorSpace;
renderer.toneMapping = THREE.NoToneMapping;
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
const scene = new THREE.Scene();
scene.background = ov.background.clone(); // the sky as Roblox's own render of this stage shows it (AvatarEditor*.png)
scene.fog = new THREE.Fog(ov.fogColor, ov.fogStart, ov.fogEnd);
const camera = new THREE.PerspectiveCamera(70, 1, 0.1, 2000);
// The scene asset includes a ColorCorrectionEffect. Apply it to the rendered
// scene, after lighting, rather than changing the textures or the UI colours.
const stageTarget = new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, samples: 4 });
const correction = new THREE.Vector3(0, 0, 0);
const postScene = new THREE.Scene(), postCamera = new THREE.Camera();
postScene.add(new THREE.Mesh(new THREE.PlaneGeometry(2, 2), new THREE.ShaderMaterial({
  uniforms: { image: { value: stageTarget.texture }, correction: { value: correction } },
  vertexShader: 'varying vec2 vUv; void main(){vUv=uv;gl_Position=vec4(position.xy,0.,1.);}',
  fragmentShader: `uniform sampler2D image; uniform vec3 correction; varying vec2 vUv;
    void main(){
      gl_FragColor=texture2D(image,vUv);
      #include <colorspace_fragment>
      vec3 c=gl_FragColor.rgb;
      float grey=dot(c,vec3(.299,.587,.114));
      c=mix(vec3(grey),c,1.+correction.z);
      c=(c-.5)*(1.+correction.y)+.5+correction.x;
      gl_FragColor=vec4(clamp(c,0.,1.),gl_FragColor.a);
    }`, depthTest: false, depthWrite: false
})));
function renderStage(){
  const size=renderer.getDrawingBufferSize(new THREE.Vector2());
  if(stageTarget.width!==size.x||stageTarget.height!==size.y)stageTarget.setSize(size.x,size.y);
  renderer.setRenderTarget(stageTarget);renderer.render(scene,camera);
  renderer.setRenderTarget(null);renderer.render(postScene,postCamera);
}

// Ambient + OutdoorAmbient, the sun (white x Brightness, tinted by ColorShift_Top) and the light ColorShift_Bottom
// throws on surfaces facing away from it
scene.add(new THREE.AmbientLight(ov.ambient.clone().add(LIGHTING.outdoorAmbient), K_AMBIENT));
// EnvironmentDiffuseScale: diffuse light from the skybox (AvatarExperienceSkyboxDarkTheme / LightPixel), from above
scene.add(new THREE.HemisphereLight(ov.sky, ov.floor, ov.envDiffuse * K_ENV));
const sunDir = sunDirection(LIGHTING.clockTime, LIGHTING.latitude);
const sun = new THREE.DirectionalLight(new THREE.Color(1, 1, 1).lerp(LIGHTING.colorShiftTop, K_SHIFT), LIGHTING.brightness * K_SUN);
sun.position.copy(sunDir).multiplyScalar(100);
sun.castShadow=true;sun.shadow.mapSize.set(2048,2048);
Object.assign(sun.shadow.camera,{left:-18,right:18,top:18,bottom:-18,near:1,far:180});
sun.shadow.bias=-.0002;sun.shadow.normalBias=.025;
scene.add(sun);
const counter = new THREE.DirectionalLight(LIGHTING.colorShiftBottom, LIGHTING.brightness * K_SUN * K_SHIFT);
counter.position.copy(sunDir).multiplyScalar(-100); scene.add(counter);

// where the character stands on the stage and the editor camera that looks at it (fitted to AvatarEditor.png)
const CLASSIC = root.dataset.scene === 'classic'; // the 2016-18 avatar editor room (render/tools/bake-classic-scene.js)
const STAND = new THREE.Vector3(-2.5, 0, 0);
let FACE = 0, CLASSIC_YAW = 0; // the horizontal angle (from +X, toward +Z) the avatar looks along
let stageCam = { eye: new THREE.Vector3(14, 4.8, -1), target: new THREE.Vector3(-2.5, 3.6, -1), fov: 32 };
if (params.get('cam')) { const c = params.get('cam').split(',').map(Number); stageCam = { eye: new THREE.Vector3(c[0], c[1], c[2]), target: new THREE.Vector3(c[3], c[4], c[5]), fov: c[6] || 70 }; }

const classicTextures = new Map();
function classicTexture(file) {
  if (!classicTextures.has(file)) {
    const t = new THREE.TextureLoader().load('/avatar-studio/classic-tex/' + file);
    t.colorSpace = THREE.SRGBColorSpace; t.wrapS = t.wrapT = THREE.RepeatWrapping; t.anisotropy = 4; classicTextures.set(file, t);
  }
  return classicTextures.get(file);
}
async function loadClassicStage() {
  const [meta, bin] = await Promise.all([fetch('/avatar-studio/classic-scene.json').then(r => r.json()), fetch('/avatar-studio/classic-scene.bin').then(r => r.arrayBuffer())]);
  for (const p of meta.parts) {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(new Float32Array(bin, p.position, p.vertices * 3), 3));
    g.setAttribute('normal', new THREE.BufferAttribute(new Float32Array(bin, p.normal, p.vertices * 3), 3));
    if (p.uv !== undefined) g.setAttribute('uv', new THREE.BufferAttribute(new Float32Array(bin, p.uv, p.vertices * 2), 2));
    g.setIndex(new THREE.BufferAttribute(new Uint32Array(bin, p.index, p.triangles * 3), 1));
    const color = new THREE.Color(p.color);
    g.computeBoundingBox(); const sz = g.boundingBox.getSize(new THREE.Vector3());
    if (sz.x > 20 && sz.z > 20 && sz.y < 0.6 && color.r + color.g + color.b < 0.4) color.set('#7b5232'); // the floor's plank texture, as its average colour
    const mat = new THREE.MeshLambertMaterial({ color, side: THREE.DoubleSide });
    if (p.tex) {
      mat.map = classicTexture(p.tex); mat.color.set(0xffffff);
      if (p.alpha) { mat.transparent = true; mat.alphaTest = 0.05; mat.depthWrite = false; mat.polygonOffset = true; mat.polygonOffsetFactor = -2; }
    }
    const m = new THREE.Mesh(g, mat); m.name = p.name; scene.add(m);
  }
  // the editor's lighting (AvatarEditor.rbxl): Brightness 1, OutdoorAmbient 0.5, plus the room's warm point lights
  const L = meta.lighting;
  scene.background = new THREE.Color('#d9b98e'); scene.fog = null;
  scene.add(new THREE.AmbientLight(new THREE.Color(L.outdoorAmbient).add(new THREE.Color(L.ambient)), 2.6));
  const sun = new THREE.DirectionalLight(0xffffff, L.brightness * 1.3); sun.position.set(-0.4, 1, -0.5).multiplyScalar(100); scene.add(sun);
  for (const l of meta.lights.filter(l => l.type === 'PointLight')) { const pl = new THREE.PointLight(new THREE.Color(l.color), l.brightness * 25, l.range * 2, 1.4); pl.position.fromArray(l.position); scene.add(pl); }
  STAND.fromArray(meta.stand);
  // the editor camera (CameraController.lua) looks at the character from the room's corner; the character turns to face it
  const eye = new THREE.Vector3().fromArray(meta.camera.position), focus = new THREE.Vector3().fromArray(meta.camera.focus);
  const fx = eye.x - STAND.x, fz = eye.z - STAND.z; FACE = Math.atan2(fz, fx); CLASSIC_YAW = Math.atan2(-fx, -fz);
  stageCam = { eye, target: focus, fov: 50 };
  if (params.get('cam')) { const c = params.get('cam').split(',').map(Number); stageCam = { eye: new THREE.Vector3(c[0], c[1], c[2]), target: new THREE.Vector3(c[3], c[4], c[5]), fov: c[6] || 50 }; }
  // the spotlight beam over the rug (the LightPart's SurfaceLight shining up)
  const beam = new THREE.Mesh(new THREE.CylinderGeometry(1.0, 3.0, 9, 32, 1, true), new THREE.MeshBasicMaterial({ color: 0xffe9a8, transparent: true, opacity: 0.045, depthWrite: false, blending: THREE.AdditiveBlending, side: THREE.DoubleSide }));
  beam.position.set(STAND.x, STAND.y + 4.5, STAND.z); scene.add(beam);
  const shadow = new THREE.Mesh(new THREE.CircleGeometry(1.6, 32), new THREE.MeshBasicMaterial({ color: 0, transparent: true, opacity: 0.35, depthWrite: false }));
  shadow.rotation.x = -Math.PI / 2; shadow.position.set(STAND.x, STAND.y + 0.03, STAND.z); scene.add(shadow);
}
async function loadStage() {
  if (CLASSIC) return loadClassicStage();
  const [meta, bin] = await Promise.all([fetch('/avatar-studio/avatar-scene.json').then(r => r.json()), fetch('/avatar-studio/avatar-scene.bin').then(r => r.arrayBuffer())]);
  const cc=meta.colorCorrection||{};correction.set(cc.brightness||0,cc.contrast||0,cc.saturation||0);
  for (const p of meta.parts) {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(new Float32Array(bin, p.position, p.vertices * 3), 3));
    g.setAttribute('normal', new THREE.BufferAttribute(new Float32Array(bin, p.normal, p.vertices * 3), 3));
    g.setIndex(new THREE.BufferAttribute(new Uint32Array(bin, p.index, p.triangles * 3), 1));
    const color = p.name === 'BackPanel' ? ov.floor : ov.blocks;
    const m = new THREE.Mesh(g, new THREE.MeshLambertMaterial({ color, side: THREE.DoubleSide }));
    m.castShadow=true;m.receiveShadow=true;
    m.name = p.name; if (p.name === 'BackPanel') m.visible = false; // the cyclorama panel: hidden on the avatar page
    scene.add(m);
  }
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(meta.baseplate.size[0], meta.baseplate.size[2]), new THREE.MeshLambertMaterial({ color: ov.floor }));
  floor.receiveShadow=true;floor.rotation.x = -Math.PI / 2; scene.add(floor);
  // CharacterSpotLight (brightness from the theme) and the two side lights setLighting switches on, as placed in AvatarSceneNew
  for (const l of meta.lights) {
    const brightness = l.name === 'CharacterSpotLight' ? ov.spot : l.brightness;
    const s = new THREE.SpotLight(new THREE.Color(l.color), brightness * K_SPOT, l.range, l.angle * DEG / 2, 0.5, 2);
    s.position.fromArray(l.position); s.target.position.copy(s.position).add(new THREE.Vector3().fromArray(l.direction));
    scene.add(s, s.target);
  }
  const shadowTex = await new THREE.TextureLoader().loadAsync('/avatar-studio/avatar-shadow.png');
  const shadow = new THREE.Mesh(new THREE.PlaneGeometry(meta.shadow.size[0] * 0.75, meta.shadow.size[2] * 0.75), new THREE.MeshBasicMaterial({ color: 0x000000, map: shadowTex, transparent: true, opacity: 1 - meta.shadow.transparency, depthWrite: false }));
  shadow.rotation.x = -Math.PI / 2; shadow.position.set(STAND.x, 0.02, STAND.z); shadow.name = 'shadow'; scene.add(shadow);
}

// ---------- avatar ----------
const avatarRoot = new THREE.Group(); scene.add(avatarRoot);
const avatarPivot = new THREE.Group(); avatarRoot.add(avatarPivot); // spins with drag
const avatarModel = new THREE.Group(); avatarPivot.add(avatarModel); // OBJ space -> stage space
let groups = {}, aabb = null, state = null, avatarRequest = 0, anim = null;
let yaw = 0;

async function loadAvatar(emote) {
  const request=++avatarRequest;
  $('loading').hidden = false;
  try {
  const nextState = await api('/avatar-studio/api/state?' + new URLSearchParams({...(emote?{emote}:{}),...(MODE==='profile-picture'?{preview:'true'}:{})}));
  const man = await fetch(nextState.manifest).then(r => r.json());
  const base = '/thumbs/3d/';
  const [mtlText, objText] = await Promise.all([fetch(base + man.mtl).then(r => r.text()), fetch(base + man.obj).then(r => r.text())]);
  const mtl = new MTLLoader().setResourcePath(base).parse(mtlText, base); mtl.preload();
  for (const m of Object.values(mtl.materials)) {
    if (m.map) m.map.colorSpace = THREE.SRGBColorSpace;
    // the export's map_d only cuts decals out: alpha-test instead of blending, so the body never sorts see-through
    m.side = THREE.FrontSide; m.shininess = 8; m.transparent = false; m.alphaTest = m.map ? 0.5 : 0; m.alphaMap = null;
  }
  const obj = new OBJLoader().setMaterials(mtl).parse(objText);
  if(request!==avatarRequest)return false;
  state=nextState;
  avatarModel.clear(); groups = {};
  obj.traverse(o => { if (o.isMesh) { o.castShadow=true;o.receiveShadow=true;groups[o.name] = o; o.matrixAutoUpdate = false; o.userData.base = new THREE.Matrix4(); } });
  anim = state.anim && state.anim.frames > 0 ? state.anim : null;
  avatarModel.add(obj, gizmo);
  aabb = man.aabb;
  // feet on the floor at STAND, facing the camera (+X): Roblox characters face -Z
  const cx = (aabb.min.x + aabb.max.x) / 2, cz = (aabb.min.z + aabb.max.z) / 2;
  avatarModel.position.set(-cx, -aabb.min.y, -cz);
  avatarRoot.position.copy(STAND); avatarRoot.rotation.y = CLASSIC ? CLASSIC_YAW : -Math.PI / 2;
  applyRefinements();
  
  return true;
  } finally { if(request===avatarRequest) $('loading').hidden=true; }
}
function applyRefinements() {
  for (const acc of state?.accessories || []) {
    const mesh = groups[acc.group]; if (!mesh) continue;
    mesh.userData.base.copy(refineMatrix(acc, metas.get(acc.id) ?? acc.meta));
  }
  poseAvatar(performance.now());
}
// the idle (or the chosen emote) playing on the baked avatar: every rigid part moves by M(t) = world(t) * world(baked)^-1
const partMat = new THREE.Matrix4();
function partMatrix(part, now) {
  if (!anim || !anim.parts[part]) return null;
  const i = (Math.floor(now / 1000 * anim.fps) % anim.frames) * 12, a = anim.parts[part];
  return partMat.set(a[i + 3], a[i + 4], a[i + 5], a[i], a[i + 6], a[i + 7], a[i + 8], a[i + 1], a[i + 9], a[i + 10], a[i + 11], a[i + 2], 0, 0, 0, 1);
}
function poseAvatar(now) {
  for (const [name, mesh] of Object.entries(groups)) {
    const m = partMatrix(anim?.groupPart[name], now);
    if (m) mesh.matrix.copy(m).multiply(mesh.userData.base); else mesh.matrix.copy(mesh.userData.base);
  }
  placeGizmo(now);
}
// world height of the avatar (stage units)
const avatarHeight = () => aabb ? aabb.max.y - aabb.min.y : 5;

// ---------- camera ----------
let framing = 'stage'; // 'stage' | 'closeup' | 'fullbody'
const ppeCam = { distanceScale: 1, yRotDeg: 0, fieldOfViewDeg: 30 };
function customizedCamera(base) {
  const target=base.target.slice(),delta=base.position.map((v,i)=>v-target[i]);
  const fov=ppeCam.fieldOfViewDeg??base.fov;
  const radius=Math.hypot(...delta)*Math.tan(base.fov*DEG/2)/Math.tan(fov*DEG/2)*ppeCam.distanceScale;
  const a=Math.atan2(-delta[0],-delta[2])+ppeCam.yRotDeg*DEG,pitch=Math.asin(delta[1]/Math.hypot(...delta));
  return {target,position:[target[0]-Math.sin(a)*Math.cos(pitch)*radius,target[1]+Math.sin(pitch)*radius,target[2]-Math.cos(a)*Math.cos(pitch)*radius],fov};
}
function updateCamera(width=canvas.clientWidth,height=canvas.clientHeight) {
  renderer.setSize(width,height,false);camera.aspect=width/Math.max(1,height);
  const base=state?.cameras?.[framing==='closeup'?'headshot':'fullbody'];
  if(framing!=='stage'&&base&&aabb){ // the avatar-relative camera needs the avatar: without it (still loading, or failed) it would look at empty scenery
    const view=customizedCamera(base);avatarRoot.updateMatrixWorld(true);
    // Preserve square thumbnail framing in the editor's tall, narrow viewport.
    camera.fov=2*Math.atan(Math.tan(view.fov*DEG/2)/Math.min(1,camera.aspect))/DEG;
    camera.position.copy(new THREE.Vector3().fromArray(view.position).add(avatarModel.position).applyMatrix4(avatarRoot.matrixWorld));
    camera.lookAt(new THREE.Vector3().fromArray(view.target).add(avatarModel.position).applyMatrix4(avatarRoot.matrixWorld));
  }else{
    camera.fov=stageCam.fov;camera.position.copy(stageCam.eye);camera.lookAt(stageCam.target);
  }
  camera.updateProjectionMatrix();
}
// The profile editor uses the same native shaders, lighting and camera as saved
// thumbnails. The Three stage remains the background, rather than relighting the avatar.
let nativeFrame=null,nativeQueue=Promise.resolve();
async function initNativePreview(){
  if(MODE!=='profile-picture')return;
  nativeFrame=document.createElement('iframe');nativeFrame.title='';nativeFrame.setAttribute('aria-hidden','true');
  nativeFrame.style.cssText='position:absolute;left:-10000px;width:1px;height:1px;border:0';
  nativeFrame.src='/avatar-studio/native';document.body.append(nativeFrame);
  await new Promise((resolve,reject)=>{const start=Date.now(),timer=setInterval(()=>{
    const w=nativeFrame.contentWindow;
    if(w?.__error){clearInterval(timer);reject(new Error(w.__error));}
    else if(w?.__ready){clearInterval(timer);resolve();}
    else if(Date.now()-start>30000){clearInterval(timer);reject(new Error('Thumbnail preview could not be loaded.'));}
  },50);});

}
async function nativeSnapshot(kind){
  const selected=state?.previews?.[kind==='closeup'?'headshot':'fullbody'];
  const base=selected?.camera||state?.cameras?.[kind==='closeup'?'headshot':'fullbody'];
  if(!nativeFrame?.contentWindow?.__ready||!base)return null;
  const view=customizedCamera(base),q=new URLSearchParams({m:selected?.hash||state.manifest.split('/').pop(),s:'420',type:kind==='closeup'?'AvatarHeadshot':'Avatar',camera:[...view.position,...view.target,view.fov].join(',')});
  nativeQueue=nativeQueue.catch(()=>{}).then(()=>nativeFrame.contentWindow.renderNative(q.toString()));
  return nativeQueue;
}
// Keep the editable avatar as geometry in the stage; native snapshots are final choices only.
function frame(now) {
  poseAvatar(now); avatarPivot.rotation.y = yaw; updateCamera();
  renderStage(); requestAnimationFrame(frame);
}

// drag to spin the avatar (the camera page's drag turns the camera instead, like its Rotate slider)
let drag = null;
canvas.addEventListener('pointerdown', e => { drag = { x: e.clientX, yaw, rot: ppeCam.yRotDeg }; canvas.setPointerCapture(e.pointerId); canvas.classList.add('dragging'); });
canvas.addEventListener('pointermove', e => {
  if (!drag) return; const dx = e.clientX - drag.x;
  if (MODE === 'profile-picture' && page === 'camera') { setRotate(drag.rot - dx * 0.3); }
  else yaw = drag.yaw + dx * 0.01;
});
const endDrag = () => { drag = null; canvas.classList.remove('dragging'); };
canvas.addEventListener('pointerup', endDrag); canvas.addEventListener('pointercancel', endDrag);

// ---------- prompts ----------
function prompt({ title, body, yes, no }) {
  $('prompt-title').textContent = title; $('prompt-body').textContent = body; $('prompt-yes').textContent = yes; $('prompt-no').textContent = no;
  $('prompt').hidden = false;
  return new Promise(res => {
    const done = v => { $('prompt').hidden = true; $('prompt-yes').onclick = $('prompt-no').onclick = null; res(v); };
    $('prompt-yes').onclick = () => done(true); $('prompt-no').onclick = () => done(false);
  });
}
let toastTimer;
function toast(text) { const t = $('toast'); t.textContent = text; t.hidden = false; clearTimeout(toastTimer); toastTimer = setTimeout(() => { t.hidden = true; }, 2600); }
function leave() {
  if (document.referrer && new URL(document.referrer).origin === location.origin && history.length > 1) history.back();
  else location.href = '/my/avatar';
}

// =====================================================================================================
// Accessory Adjustment
// =====================================================================================================
const metas = new Map();     // catalog item id -> edited meta
let selected = null, tool = 'position';
const AXES = [['X', 'var(--axis-x)'], ['Y', 'var(--axis-y)'], ['Z', 'var(--axis-z)']];
const SUFFIX = { position: 'Position', rotation: 'Rotation', scale: 'Scale' };
const neutral = t => t === 'scale' ? 1 : 0;
const blankMeta = () => ({ position: { X: 0, Y: 0, Z: 0 }, rotation: { X: 0, Y: 0, Z: 0 }, scale: { X: 1, Y: 1, Z: 1 } });
const metaOf = acc => metas.get(acc.id) ?? acc.meta ?? blankMeta();
const sameMeta = (a, b) => ['position', 'rotation', 'scale'].every(g => ['X', 'Y', 'Z'].every(k => Math.abs((a?.[g]?.[k] ?? neutral(g)) - (b?.[g]?.[k] ?? neutral(g))) < 1e-6));
const dirty = () => (state?.accessories || []).some(a => metas.has(a.id) && !sameMeta(metas.get(a.id), a.meta));

async function initAdjust() {
  $('aa').hidden = false;
  const accs = state.accessories;
  if (!accs.length) { $('aa-empty').hidden = false; return; }
  const urls = await thumbs(accs.map(a => a.id));
  $('aa-items').innerHTML = '';
  for (const a of accs) {
    const b = document.createElement('button'); b.className = 'rail-tile'; b.dataset.id = a.id; b.title = a.name; b.setAttribute('aria-label', a.name);
    const img = document.createElement('img'); img.alt = ''; img.src = urls[a.id] || ''; b.append(img);
    b.onclick = () => select(selected?.id === a.id ? null : a.id);
    $('aa-items').append(b);
  }
}
function select(id) {
  selected = id == null ? null : state.accessories.find(a => a.id === id) || null;
  for (const b of $('aa-items').children) b.classList.toggle('selected', +b.dataset.id === id);
  $('aa-controls').hidden = !selected; renderSliders(); placeGizmo();
}
function renderSliders() {
  const box = $('aa-sliders'); box.innerHTML = ''; if (!selected) return;
  const m = metaOf(selected), lo = selected.lower[tool], hi = selected.upper[tool];
  for (const [axis, color] of AXES) {
    const key = axis.toLowerCase() + SUFFIX[tool];
    const row = document.createElement('label'); row.className = 'slider-row';
    const name = document.createElement('span'); name.className = 'axis'; name.style.setProperty('--axis-color', color); name.textContent = axis;
    const input = document.createElement('input'); input.type = 'range';
    input.min = lo[key]; input.max = hi[key]; input.step = tool === 'rotation' ? 1 : 0.01; input.value = m[tool]?.[axis] ?? neutral(tool);
    input.style.setProperty('--track', color);
    const out = document.createElement('output');
    const show = () => {
      const v = +input.value; out.textContent = tool === 'rotation' ? Math.round(v) + 'Â°' : tool === 'scale' ? v.toFixed(2) + 'x' : v.toFixed(2);
      input.style.setProperty('--fill', ((v - input.min) / (input.max - input.min) * 100) + '%');
    };
    input.oninput = () => {
      const next = structuredClone(metaOf(selected)); (next[tool] ||= { X: neutral(tool), Y: neutral(tool), Z: neutral(tool) })[axis] = +input.value;
      metas.set(selected.id, next); show(); applyRefinements(); $('aa-save').disabled = !dirty();
    };
    show(); row.append(name, input, out); box.append(row);
  }
}
document.querySelectorAll('.segmented button').forEach(b => b.onclick = () => {
  tool = b.dataset.tool; document.querySelectorAll('.segmented button').forEach(x => x.classList.toggle('selected', x === b));
  renderSliders(); placeGizmo();
});
$('aa-reset').onclick = async () => {
  if (!selected) return;
  if (!await prompt({ title: 'Reset', body: 'Reset this accessory to its original position, rotation and size?', yes: 'Reset', no: 'Cancel' })) return;
  metas.set(selected.id, blankMeta()); renderSliders(); applyRefinements(); $('aa-save').disabled = !dirty();
};
$('aa-save').onclick = async () => {
  $('aa-save').disabled = true;
  try {
    await api('/_h/avatar/v2/avatar/set-wearing-assets', { method: 'POST', body: JSON.stringify({ assets: state.worn.map(w => ({ id: w.id, meta: metas.get(w.id) ?? w.meta ?? undefined })) }) });
    for (const a of state.accessories) if (metas.has(a.id)) a.meta = metas.get(a.id);
    for (const w of state.worn) if (metas.has(w.id)) w.meta = metas.get(w.id);
    toast('Changes saved');
  } catch (e) { toast(e.message); $('aa-save').disabled = !dirty(); }
};
$('aa-back').onclick = async () => {
  if (dirty() && !await prompt({ title: 'Unsaved Changes', body: 'The changes you made will not be saved if you leave.', yes: 'Leave', no: 'Stay' })) return;
  leave();
};

// gizmo: axis lines (Move), rings (Rotate) or handles (Scale) at the accessory's attachment, drawn on top
const gizmo = new THREE.Group(); gizmo.matrixAutoUpdate = false; gizmo.renderOrder = 999; avatarModel.add(gizmo);
const AXIS_COLORS = [0xff4f4f, 0x48d46a, 0x3d8bff];
function gizmoMat(c) { return new THREE.MeshBasicMaterial({ color: c, depthTest: false, depthWrite: false, transparent: true, opacity: 0.95 }); }
function buildGizmo() {
  gizmo.clear();
  const L = 1.1;
  AXIS_COLORS.forEach((c, i) => {
    const dir = [new THREE.Euler(0, 0, -Math.PI / 2), new THREE.Euler(0, 0, 0), new THREE.Euler(Math.PI / 2, 0, 0)][i];
    if (tool === 'rotation') {
      const ring = new THREE.Mesh(new THREE.TorusGeometry(0.85, 0.025, 8, 64), gizmoMat(c));
      ring.rotation.copy([new THREE.Euler(0, Math.PI / 2, 0), new THREE.Euler(Math.PI / 2, 0, 0), new THREE.Euler(0, 0, 0)][i]);
      gizmo.add(ring);
    } else {
      const shaft = new THREE.Mesh(new THREE.CylinderGeometry(0.02, 0.02, L * 2, 8), gizmoMat(c)); shaft.rotation.copy(dir); gizmo.add(shaft);
      for (const sgn of [1, -1]) {
        const tip = tool === 'scale' ? new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.12, 0.12), gizmoMat(c)) : new THREE.Mesh(new THREE.ConeGeometry(0.07, 0.2, 12), gizmoMat(c));
        const v = [new THREE.Vector3(1, 0, 0), new THREE.Vector3(0, 1, 0), new THREE.Vector3(0, 0, 1)][i].multiplyScalar(L * sgn);
        tip.position.copy(v); tip.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), v.clone().normalize()); gizmo.add(tip);
      }
    }
  });
  const dot = new THREE.Mesh(new THREE.SphereGeometry(0.06, 16, 12), gizmoMat(0xffffff)); gizmo.add(dot);
  gizmo.traverse(o => { o.renderOrder = 999; });
}
let gizmoTool = null;
function placeGizmo(now = performance.now()) {
  if (MODE !== 'adjust' || !selected) { gizmo.visible = false; return; }
  if (gizmoTool !== tool) { buildGizmo(); gizmoTool = tool; }
  const P = metaOf(selected).position || {};
  gizmo.matrix.copy(cfm(selected.attachWorld).multiply(new THREE.Matrix4().makeTranslation(P.X || 0, P.Y || 0, P.Z || 0)));
  const pm = partMatrix(anim?.groupPart[selected.group], now); if (pm) gizmo.matrix.premultiply(pm);
  gizmo.visible = true;
}

// =====================================================================================================
// Edit Profile Picture
// =====================================================================================================
const PAGES = ['emotes', 'camera', 'final'];
let page = 'emotes', emote = null, thumbType = 1;
function setRotate(v) { ppeCam.yRotDeg = Math.max(-60, Math.min(60, Math.round(v))); const r = $('cam-rotate'); r.value = ppeCam.yRotDeg; fill(r); }
function fill(r) { r.style.setProperty('--fill', ((r.value - r.min) / (r.max - r.min) * 100) + '%'); }
const zoomToScale = v => Math.pow(2, (50 - v) / 50);
const scaleToZoom = s => Math.round(50 - Math.log2(s) * 50);

async function initProfilePicture() {
  $('ppe').hidden = false;
  const saved = state.thumbnailCustomizations.find(c => c.thumbnailType === 1) || state.thumbnailCustomizations.find(c => c.thumbnailType === 2);
  if (saved) {
    thumbType = saved.thumbnailType; emote = saved.emoteAssetId || null;
    Object.assign(ppeCam, saved.camera || {});
  }
  $('cam-zoom').value = scaleToZoom(ppeCam.distanceScale); fill($('cam-zoom')); setRotate(ppeCam.yRotDeg);
  document.querySelectorAll('.final-choice').forEach(b => { const on = +b.dataset.type === thumbType; b.classList.toggle('selected', on); b.setAttribute('aria-checked', on); });
  await renderEmotes();
  if (emote) await loadAvatar(emote);
  showPage('emotes');
}
async function renderEmotes() {
  const grid = $('emote-grid'); grid.innerHTML = '';
  if (!state.emotes.length) { const p = document.createElement('p'); p.className = 'emote-empty'; p.textContent = "You don't own any emotes yet."; grid.append(p); return; }
  const urls = await thumbs(state.emotes.map(e => e.id));
  for (const e of state.emotes) {
    const tile = document.createElement('div'); tile.className = 'emote-tile' + (e.id === emote ? ' selected' : '');
    tile.innerHTML = '<button class="thumb" type="button"><img alt=""><span class="check"><i class="bi">check</i></span></button><a class="details">Details</a><span class="name"></span>';
    tile.querySelector('img').src = urls[e.id] || '';
    tile.querySelector('.name').textContent = e.name;
    tile.querySelector('.details').href = '/catalog/' + e.id + '/';
    tile.querySelector('.details').onclick = ev => ev.stopPropagation();
    tile.querySelector('.thumb').onclick = async () => {
      const next=emote===e.id?null:e.id;
      grid.querySelectorAll('.thumb').forEach(b=>b.disabled=true);
      try{
        if(await loadAvatar(next)){emote=next;grid.querySelectorAll('.emote-tile').forEach(t=>t.classList.remove('selected'));if(emote)tile.classList.add('selected');}
      }catch(err){toast(err.message);}
      finally{grid.querySelectorAll('.thumb').forEach(b=>b.disabled=false);}
    };
    grid.append(tile);
  }
}
// the Final page's two choices show what each framing looks like, drawn from the live stage
function snapshot(kind) {
  const keep = framing;
  try {
    framing = kind; updateCamera(420, 420); renderStage();
    return canvas.toDataURL('image/png');
  } finally { framing = keep; updateCamera(); renderStage(); }
}
async function showPage(p) {
  page = p;
  if (p === 'final') {
    if (!nativeFrame) await initNativePreview().catch(() => {});
    const y = yaw; yaw = 0; avatarPivot.rotation.y = 0;
    document.querySelector('.final-frame.closeup').style.backgroundImage = 'url(' + ((await nativeSnapshot('closeup')) || snapshot('closeup')) + ')';
    document.querySelector('.final-frame.fullbody').style.backgroundImage = 'url(' + ((await nativeSnapshot('fullbody')) || snapshot('fullbody')) + ')';
    yaw = y;
  }
  document.querySelectorAll('.ppe-page').forEach(x => { x.hidden = x.dataset.page !== p; });
  framing = p === 'emotes' ? 'fullbody' : p === 'camera' ? 'closeup' : thumbType === 1 ? 'closeup' : 'fullbody';
  $('ppe-left').textContent = p === 'emotes' ? 'Revert' : 'Back';
  $('ppe-right').textContent = p === 'final' ? 'Save' : 'Next';
  if (p !== 'camera') yaw = 0;
}
$('ppe-right').onclick = async () => {
  if (page !== 'final') return showPage(PAGES[PAGES.indexOf(page) + 1]);
  $('ppe-right').disabled = true;
  try {
    await api('/_h/avatar/v1/avatar/thumbnail-customization', { method: 'POST', body: JSON.stringify({ thumbnailType: thumbType, emoteAssetId: emote, camera: { ...ppeCam } }) });
    await api('/_h/avatar/v1/avatar/redraw-thumbnail', { method: 'POST', body: '{}' }).catch(() => {});
    toast('Profile picture saved successfully');
  } catch (e) { toast(e.message || 'Failed to update profile picture'); }
  $('ppe-right').disabled = false;
};
$('ppe-left').onclick = async () => {
  if (page !== 'emotes') return showPage(PAGES[PAGES.indexOf(page) - 1]);
  if (!await prompt({ title: 'Revert to Default', body: 'Change your profile picture back to the default look?', yes: 'Revert', no: 'Cancel' })) return;
  try {
    await Promise.all([1, 2].map(t => api('/_h/avatar/v1/avatar/thumbnail-customization/' + t, { method: 'DELETE' })));
    emote = null; Object.assign(ppeCam, { distanceScale: 1, yRotDeg: 0, fieldOfViewDeg: 30 });
    $('cam-zoom').value = 50; fill($('cam-zoom')); setRotate(0);
    await renderEmotes(); await loadAvatar(null);
    toast('Profile picture changed!');
  } catch (e) { toast(e.message); }
};
$('ppe-back').onclick = leave;
$('cam-zoom').oninput = e => { ppeCam.distanceScale = +zoomToScale(+e.target.value).toFixed(3); fill(e.target); };
$('cam-rotate').oninput = e => { setRotate(+e.target.value); };
$('cam-default').onclick = () => { ppeCam.distanceScale = 1; setRotate(0); $('cam-zoom').value = 50; fill($('cam-zoom')); };
document.querySelectorAll('.final-choice').forEach(b => b.onclick = () => {
  thumbType = +b.dataset.type;
  document.querySelectorAll('.final-choice').forEach(x => { const on = x === b; x.classList.toggle('selected', on); x.setAttribute('aria-checked', on); });
  framing = thumbType === 1 ? 'closeup' : 'fullbody';
});

$('studio-retry').onclick = () => location.reload();


// ---------- ?debug=1: an on-screen report of what the page is doing (for bug reports) ----------
if (params.has('debug')) {
  const errors = [];
  addEventListener('error', e => errors.push(String(e.message || e)));
  addEventListener('unhandledrejection', e => errors.push('promise: ' + String(e.reason && e.reason.message || e.reason)));
  const box = document.createElement('pre');
  box.style.cssText = 'position:fixed;left:6px;bottom:6px;z-index:99999;margin:0;max-width:96vw;max-height:55vh;overflow:auto;background:rgba(0,0,0,.82);color:#9f9;font:11px/1.35 monospace;padding:6px 8px;border-radius:6px;white-space:pre-wrap;pointer-events:none';
  document.body.append(box);
  const f = v => Array.isArray(v) ? '[' + v.map(x => (+x).toFixed(2)).join(', ') + ']' : (v && v.x !== undefined ? '[' + [v.x, v.y, v.z].map(x => x.toFixed(2)).join(', ') + ']' : String(v));
  setInterval(() => {
    try {
      box.textContent = [
        'build ' + (document.querySelector('meta[name=studio-build]')?.content || 'none (old page)'),
        'mode ' + MODE + '  scene ' + root.dataset.scene + '  theme ' + THEME + '  page ' + (typeof page !== 'undefined' ? page : '-') + '  framing ' + framing,
        'window ' + innerWidth + 'x' + innerHeight + ' dpr ' + devicePixelRatio + '  canvas ' + canvas.clientWidth + 'x' + canvas.clientHeight,
        'camera pos ' + f(camera.position) + ' fov ' + camera.fov.toFixed(1) + ' aspect ' + camera.aspect.toFixed(2),
        'stageCam eye ' + f(stageCam.eye) + ' target ' + f(stageCam.target),
        'avatar ' + (aabb ? 'aabb ' + f([aabb.min.x, aabb.min.y, aabb.min.z]) + ' .. ' + f([aabb.max.x, aabb.max.y, aabb.max.z]) : 'NOT LOADED') + '  root ' + f(avatarRoot.position) + ' visible ' + avatarRoot.visible,
        'state ' + (state ? 'ok  accessories ' + (state.accessories || []).length + '  worn ' + (state.worn || []).length + '  cameras ' + Object.keys(state.cameras || {}).join('/') + '  type ' + state.avatarType : 'NONE'),
        'anim ' + (anim ? anim.frames + ' frames @' + anim.fps + 'fps, parts ' + Object.keys(anim.parts).length : 'none (bind pose)'),
        'native snapshots ' + (nativeFrame ? 'on' : 'off') + '  ready ' + window.__ready,
        'errors ' + (errors.length ? '\n  ' + errors.slice(-6).join('\n  ') : 'none'),
      ].join('\n');
    } catch (e) { box.textContent = 'debug panel error: ' + e.message; }
  }, 500);
}

// ---------- boot ----------
(async () => {
  requestAnimationFrame(frame);
  try {
    await loadStage();
    if (params.has('nochar')) { $('loading').hidden = true; window.__ready = true; return; }
    await loadAvatar(null);
    // the native-shader snapshot only serves the final framing page: if it cannot start, the 3D stage still works
    if (MODE === 'adjust') await initAdjust(); else await initProfilePicture();
  } catch (e) { $('loading').hidden = true; $('studio-error-text').textContent = e.message || 'Something went wrong'; $('studio-error').hidden = false; }
  window.__ready = true;
})();

