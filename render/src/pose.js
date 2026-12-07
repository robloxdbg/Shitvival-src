'use strict';


const assets = require('./assets'); const { parse } = require('./rbxm');
const cache = new Map();
async function keyframes(id) {
  if (!cache.has(id)) cache.set(id, (async () => {
    const m = parse(await assets.get(String(id)));
    const out = [];
    for (const k of m.all.filter(i => i.ClassName === 'Keyframe')) {
      const pose = {}; const walk = n => { for (const c of n.children || []) if (c.ClassName === 'Pose') { if (c.props.CFrame && (c.props.Weight ?? 1) > 0) pose[c.Name] = c.props.CFrame; walk(c); } };
      walk(k); out.push({ time: +k.props.Time || 0, name: k.Name, pose });
    }
    return out.sort((a, b) => a.time - b.time);
  })());
  return cache.get(id);
}

async function poseAt(id, time = 0) {
  const pose = {};
  for (const k of await keyframes(id)) { if (k.time > time + 1e-6) break; Object.assign(pose, k.pose); }
  return pose;
}




const FALLBACK_POSE = '10921261056';

const CF = require('./cframe');

const JOINTS = [
  ['HumanoidRootPart', 'LowerTorso'], ['LowerTorso', 'UpperTorso'], ['UpperTorso', 'Head'],
  ['UpperTorso', 'LeftUpperArm'], ['LeftUpperArm', 'LeftLowerArm'], ['LeftLowerArm', 'LeftHand'],
  ['UpperTorso', 'RightUpperArm'], ['RightUpperArm', 'RightLowerArm'], ['RightLowerArm', 'RightHand'],
  ['LowerTorso', 'LeftUpperLeg'], ['LeftUpperLeg', 'LeftLowerLeg'], ['LeftLowerLeg', 'LeftFoot'],
  ['LowerTorso', 'RightUpperLeg'], ['RightUpperLeg', 'RightLowerLeg'], ['RightLowerLeg', 'RightFoot'],
];



function poseFromWorld(frame) {
  const world = {};
  for (const [n, f] of Object.entries(frame || {})) if (f?.Rotation) world[n] = { p: [0, 0, 0], r: CF.fromQuat([f.Rotation.x, f.Rotation.y, f.Rotation.z, f.Rotation.w]) };
  const pose = {};
  for (const [p0, p1] of JOINTS) {
    const a = world[p0] || (p0 === 'HumanoidRootPart' ? CF.I : null), b = world[p1];
    if (!a || !b) continue;
    pose[p1] = CF.mul(CF.inv(a), b);
  }
  return Object.keys(pose).length ? pose : null;
}

// The pose an emote (asset type 61) shows in the profile picture editor: its Animation at the ThumbnailKeyframe
// (1-based) when it has one, else the first keyframe; CurveAnimation emotes fall back to Roblox's animated manifest.
async function emotePose(emoteAssetId) {
  try {
    const m = parse(await assets.get(String(emoteAssetId)));
    const anim = m.all.find(i => i.ClassName === 'Animation');
    const id = anim && String(anim.props.AnimationId || '').match(/(\d+)\s*$/)?.[1];
    const animationId=id||String(emoteAssetId);
    const kfNum=(anim?.children||[]).find(c=>c.Name==='ThumbnailKeyframe')?.props.Value;
    const kfs=await keyframes(animationId);
    const k=kfs[Math.max(0,Math.min(kfs.length-1,(kfNum||1)-1))];
    if(k)return poseAt(animationId,k.time);
  } catch (e) { console.warn('emote pose', emoteAssetId, e.message); }
  try {
    const frames = await require('./robloxAnim').frames(String(emoteAssetId));
    return frames?.length ? poseFromWorld(frames[0]) : null;
  } catch (e) { console.warn('emote frames', emoteAssetId, e.message); return null; }
}

async function thumbnailPoseInfo(desc) {
  const idle = (desc.assets || []).find(a => (a.assetType?.id ?? a.assetTypeId) === 51);
  if (idle) {
    try {
      const m = parse(await assets.get(String(idle.id)));
      const folder = m.all.find(i => /^pose$/i.test(i.Name) && i.ClassName !== 'Animation') || m.all.find(i => /^idle$/i.test(i.Name) && i.ClassName !== 'Animation');
      const anim = (folder ? [folder, ...(folder.children || [])] : m.all).find(i => i.ClassName === 'Animation');
      const id = anim && String(anim.props.AnimationId || '').match(/(\d+)\s*$/)?.[1];
      if (id) {
        const kfNum = (anim.children || []).find(c => c.Name === 'ThumbnailKeyframe')?.props.Value;
        const kfs = await keyframes(id); const k = kfs[Math.max(0, Math.min(kfs.length - 1, (kfNum || 1) - 1))];
        if (k) return { pose: await poseAt(id, k.time), fallback: false };
      }
    } catch (e) { console.warn('idle pose', idle.id, e.message); }
    
    
    try {
      const frames = await require('./robloxAnim').frames(String(idle.id));
      const p = frames?.length ? poseFromWorld(frames[0]) : null;
      if (p) return { pose: p, fallback: false };
    } catch (e) { console.warn('idle frames', idle.id, e.message); }
  }
  return { pose: await poseAt(FALLBACK_POSE, 0), fallback: true };
}
async function thumbnailPose(desc) { return (await thumbnailPoseInfo(desc)).pose; }

// ---- animated preview (the avatar studio plays the equipped idle, or the chosen emote, on the stage) ----
// Roblox's own default idles (the Animate script's weight-9 idle for each rig type)
const DEFAULT_IDLE = { R15: '507766388', R6: '180435571' };

const animIdOf = anim => anim && String(anim.props.AnimationId || '').match(/(\d+)\s*$/)?.[1] || null;

// The Animation an emote plays (null for curve animations, which have no keyframes to sample)
async function emoteAnimationId(emoteAssetId) {
  try {
    const m = parse(await assets.get(String(emoteAssetId)));
    return animIdOf(m.all.find(i => i.ClassName === 'Animation'));
  } catch (e) { return null; }
}

// The idle an avatar plays: the equipped Animation bundle's heaviest "idle" animation, else Roblox's default for the rig
async function idleAnimationId(desc, r15) {
  const idle = r15 ? (desc.assets || []).find(a => (a.assetType?.id ?? a.assetTypeId) === 51) : null;
  if (idle) {
    try {
      const m = parse(await assets.get(String(idle.id)));
      const folder = m.all.find(i => /^idle$/i.test(i.Name) && i.ClassName !== 'Animation');
      const weight = a => (a.children || []).filter(c => c.Name === 'Weight').reduce((t, c) => t + (+c.props.Value || 0), 0);
      const anims = (folder ? (folder.children || []) : m.all).filter(i => i.ClassName === 'Animation').sort((a, b) => weight(b) - weight(a));
      const id = animIdOf(anims[0]);
      if (id) return id;
    } catch (e) { console.warn('idle animation', idle.id, e.message); }
  }
  return DEFAULT_IDLE[r15 ? 'R15' : 'R6'];
}

// Samples a KeyframeSequence into fps frames of {joint: CFrame}; each joint interpolates between the keyframes that pose it
async function sampleAnimation(id, fps = 30) {
  const kfs = await keyframes(id);
  if (!kfs.length) return null;
  const dur = kfs[kfs.length - 1].time;
  const names = new Set(); for (const k of kfs) for (const n of Object.keys(k.pose)) names.add(n);
  const tracks = {}; for (const n of names) tracks[n] = kfs.filter(k => k.pose[n]).map(k => ({ t: k.time, cf: k.pose[n] }));
  const n = dur > 0 ? Math.max(2, Math.round(dur * fps) + 1) : 1;
  const frames = [];
  for (let i = 0; i < n; i++) {
    const t = n > 1 ? (i / (n - 1)) * dur : 0, f = {};
    for (const [name, tr] of Object.entries(tracks)) {
      let a = tr[0], b = tr[tr.length - 1];
      if (t <= a.t) b = a; else if (t >= b.t) a = b; else for (let k = 0; k < tr.length - 1; k++) if (tr[k].t <= t && tr[k + 1].t >= t) { a = tr[k]; b = tr[k + 1]; break; }
      f[name] = b.t > a.t ? CF.lerp(a.cf, b.cf, (t - a.t) / (b.t - a.t)) : a.cf;
    }
    frames.push(f);
  }
  return { frames, duration: dur, fps };
}

// R6 Motor6Ds (CFrame(x,y,z, R00,R01,R02, R10,R11,R12, R20,R21,R22))
const cf12 = (x, y, z, ...r) => ({ p: [x, y, z], r });
const R6_ROOT = [-1, 0, 0, 0, 0, 1, 0, 1, 0], R6_RIGHT = [0, 0, 1, 0, 1, 0, -1, 0, 0], R6_LEFT = [0, 0, -1, 0, 1, 0, 1, 0, 0];
const R6_JOINTS = [
  ['HumanoidRootPart', 'Torso', cf12(0, 0, 0, ...R6_ROOT), cf12(0, 0, 0, ...R6_ROOT)],
  ['Torso', 'Head', cf12(0, 1, 0, ...R6_ROOT), cf12(0, -0.5, 0, ...R6_ROOT)],
  ['Torso', 'Right Arm', cf12(1, 0.5, 0, ...R6_RIGHT), cf12(-0.5, 0.5, 0, ...R6_RIGHT)],
  ['Torso', 'Left Arm', cf12(-1, 0.5, 0, ...R6_LEFT), cf12(0.5, 0.5, 0, ...R6_LEFT)],
  ['Torso', 'Right Leg', cf12(1, -1, 0, ...R6_RIGHT), cf12(0.5, 1, 0, ...R6_RIGHT)],
  ['Torso', 'Left Leg', cf12(-1, -1, 0, ...R6_LEFT), cf12(-0.5, 1, 0, ...R6_LEFT)],
];
function solveR6(pose, root) {
  const w = { HumanoidRootPart: CF.mul(root, pose?.HumanoidRootPart || CF.I) };
  for (const [p0, p1, c0, c1] of R6_JOINTS) w[p1] = CF.mul(CF.mul(CF.mul(w[p0], c0), pose?.[p1] || CF.I), CF.inv(c1));
  return w;
}

module.exports = { emoteAnimationId, idleAnimationId, sampleAnimation, solveR6, keyframes, poseAt, thumbnailPose, thumbnailPoseInfo, emotePose, poseFromWorld };
