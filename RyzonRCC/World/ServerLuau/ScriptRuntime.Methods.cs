using System.Numerics;
using RyzonRCC.Protocol;

namespace RyzonRCC.World.ServerLuau;

public sealed partial class ScriptRuntime
{
    bool CallMethod(SInst x, string method, List<object?> a, out List<object?> results)
    {
        results = new List<object?>();
        object? A(int i) => i < a.Count ? a[i] : null;
        switch (method)
        {
            case "GetPartBoundsInBox": case "GetPartBoundsInRadius":
            {
                // axis-aligned: a turned part or box counts by its unturned size
                Vector3 centre, half;
                float radius = -1;
                if (method == "GetPartBoundsInBox")
                {
                    if (A(0) is not CFrameVal at || A(1) is not Vec3Val size) return false;
                    centre = new(at.X, at.Y, at.Z); half = new Vector3(size.X, size.Y, size.Z) * 0.5f;
                }
                else
                {
                    if (A(0) is not Vec3Val at) return false;
                    radius = (float)Num(A(1)); centre = new(at.X, at.Y, at.Z); half = new(radius);
                }
                var options = A(2) as Dictionary<object, object?>;
                var listed = (options?.GetValueOrDefault("FilterDescendantsInstances") as Dictionary<object, object?>)?.Values.OfType<SInst>().ToList() ?? new();
                bool include = options?.GetValueOrDefault("FilterType") is double kind && kind == 1;
                var found = new List<object?>();
                foreach (var part in _insts.Values)
                {
                    if (part.Destroyed || !IsBasePart(part) || part.ClassName == "Terrain" || !InWorkspace(part)) continue;
                    if (listed.Count > 0 && listed.Any(l => l == part || IsAncestorOf(l, part)) != include) continue;
                    var cf = GetCFrame(part);
                    var s = part.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                    var ph = new Vector3(s.X, s.Y, s.Z) * 0.5f;
                    var p = new Vector3(cf.X, cf.Y, cf.Z);
                    if (radius >= 0)
                    {
                        if (Vector3.Distance(Vector3.Clamp(centre, p - ph, p + ph), centre) > radius) continue;
                    }
                    else if (MathF.Abs(p.X - centre.X) > half.X + ph.X || MathF.Abs(p.Y - centre.Y) > half.Y + ph.Y || MathF.Abs(p.Z - centre.Z) > half.Z + ph.Z) continue;
                    found.Add(part);
                }
                results.Add(found.ToArray());
                return true;
            }

            case "TakeDamage":
                if (x.ClassName != "Humanoid") return false;
                if (x.Parent is not null && x.Parent.Children.Any(c => c.ClassName == "ForceField")) return true;
                SetProp(x, "Health", GetFloat(x, "Health_XML", 100) - Num(A(0)));
                return true;

            case "GetMass":
            {
                if (!IsBasePart(x)) return false;
                var s = x.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                results.Add((double)(s.X * s.Y * s.Z * 0.7f));
                return true;
            }

            case "BreakJoints":
            {
                var parts = IsBasePart(x) ? new List<SInst> { x } : Descendants(x).Where(IsBasePart).ToList();
                var ids = parts.Select(p => p.Id).ToHashSet();
                var scope = x.Parent ?? x;
                foreach (var j in Descendants(scope.Parent ?? scope).Where(IsJoint).ToList())
                {
                    if (j.Data.Props.GetValueOrDefault("Part0") is uint p0 && ids.Contains(p0) ||
                        j.Data.Props.GetValueOrDefault("Part1") is uint p1 && ids.Contains(p1))
                        Destroy(j);
                }
                return true;
            }

            case "MakeJoints":
                MakeJoints(IsBasePart(x) ? [x] : Descendants(x).Where(IsBasePart).ToList());
                return true;

            case "Play": case "Resume":
                if (x.ClassName != "Sound") return false;
                SetProp(x, "Playing", false);
                SetProp(x, "Playing", true);
                Fire(x, "Played", x.Data.Props.GetValueOrDefault("SoundId") as string ?? "");
                return true;
            case "Stop": case "Pause":
                if (x.ClassName != "Sound") return false;
                SetProp(x, "Playing", false);
                Fire(x, "Stopped", "");
                return true;

            case "MoveTo":
                if (x.ClassName == "Humanoid") return true;
                if (A(0) is Vec3Val target)
                {
                    var pivot = GetPivot(x);
                    TranslateModel(x, new Vector3(target.X - pivot.X, target.Y - pivot.Y, target.Z - pivot.Z));
                }
                return true;
            case "TranslateBy": case "Move":
                if (A(0) is Vec3Val by) TranslateModel(x, new Vector3(by.X, by.Y, by.Z));
                return true;
            case "PivotTo": case "SetPrimaryPartCFrame":
                if (A(0) is CFrameVal to) PivotTo(x, to);
                return true;
            case "GetPivot": case "GetModelCFrame": case "GetPrimaryPartCFrame":
                results.Add(GetPivot(x));
                return true;
            case "GetExtentsSize": case "GetModelSize":
            {
                var parts = IsBasePart(x) ? [x] : Descendants(x).Where(IsBasePart).ToList();
                if (parts.Count == 0) { results.Add(new Vec3Val(0, 0, 0)); return true; }
                Vector3 mn = new(float.MaxValue), mx = new(float.MinValue);
                foreach (var p in parts)
                {
                    var c = GetCFrame(p);
                    var s = p.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                    var h = new Vector3(s.X, s.Y, s.Z) * 0.5f;
                    mn = Vector3.Min(mn, new Vector3(c.X, c.Y, c.Z) - h);
                    mx = Vector3.Max(mx, new Vector3(c.X, c.Y, c.Z) + h);
                }
                var e = mx - mn;
                results.Add(new Vec3Val(e.X, e.Y, e.Z));
                return true;
            }

            case "SetNetworkOwner": case "SetNetworkOwnershipAuto": case "Lock": case "Unlock": case "ApplyAngularImpulse":
            case "SetStateEnabled": case "ChangeState": case "AddAccessory": case "RemoveAccessories": case "BuildRigFromAttachments":
            case "ApplyDescription": case "SetMinutesAfterMidnight":
                return true;
            case "GetNetworkOwner": results.Add(null); return true;
            case "CanSetNetworkOwnership": results.Add(false); results.Add("not supported"); return true;
            case "GetState": results.Add(new EnumVal(8)); return true;
            case "IsGrounded": results.Add(!x.HasBody); return true;
            case "GetRootPart": results.Add(x); return true;
            case "GetConnectedParts": results.Add(new object?[] { x }); return true;
            case "GetJoints": results.Add(Array.Empty<object?>()); return true;
            case "GetAccessories": results.Add(x.Parent is null ? Array.Empty<object?>() : x.Parent.Children.Where(c => c.ClassName == "Accessory").Cast<object?>().ToArray()); return true;
            case "GetTouchingParts":
                results.Add((x.Touching ?? new()).Select(id => (object?)_insts.GetValueOrDefault(id)).Where(o => o is not null).ToArray());
                return true;
            case "GetVelocityAtPosition":
                GetProp(x, "Velocity", out var vv);
                results.Add(vv);
                return true;
            case "ApplyImpulse":
                if (A(0) is Vec3Val imp && IsBasePart(x))
                {
                    GetProp(x, "Velocity", out var cur);
                    var s = x.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                    float mass = MathF.Max(0.01f, s.X * s.Y * s.Z * 0.7f);
                    var c = cur as Vec3Val ?? new Vec3Val(0, 0, 0);
                    SetProp(x, "Velocity", new Vec3Val(c.X + imp.X / mass, c.Y + imp.Y / mass, c.Z + imp.Z / mass));
                }
                return true;

            case "EquipTool":
                if (A(0) is SInst tool && x.ClassName == "Humanoid" && x.Parent is not null)
                {
                    SetParent(tool, x.Parent);
                    Fire(tool, "Equipped", null);
                }
                return true;
            case "UnequipTools":
                if (x.ClassName == "Humanoid" && x.Parent is not null)
                {
                    var player = _insts.Values.FirstOrDefault(p => p.ClassName == "Player" && p.Data.Props.GetValueOrDefault("Character") is uint c && c == x.Parent.Id);
                    var backpack = player?.Children.FirstOrDefault(c => c.ClassName == "Backpack");
                    foreach (var t in x.Parent.Children.Where(c => c.ClassName == "Tool").ToList())
                    {
                        if (backpack is not null) { SetParent(t, backpack); Fire(t, "Unequipped"); }
                    }
                }
                return true;

            case "LoadCharacter":
                Log.Info($"ScriptRuntime: LoadCharacter on {x.Name} is not supported yet");
                return true;
            case "Kick":
                Log.Info($"ScriptRuntime: Kick({A(0)}) on {x.Name} ignored");
                return true;

            case "FindPartOnRay": case "FindPartOnRayWithIgnoreList": case "FindPartOnRayWithWhitelist": case "Raycast":
            {
                Vec3Val? origin = null, dir = null;
                if (A(0) is Dictionary<object, object?> ray)
                {
                    origin = ray.GetValueOrDefault("Origin") as Vec3Val;
                    dir = ray.GetValueOrDefault("Direction") as Vec3Val;
                }
                else if (method == "Raycast") { origin = A(0) as Vec3Val; dir = A(1) as Vec3Val; }
                if (origin is null || dir is null) { results.Add(null); return true; }
                var hit = Raycast(origin, dir, out var hitPos);
                if (method == "Raycast")
                {
                    if (hit is null) { results.Add(null); return true; }
                    results.Add(new Dictionary<object, object?> { ["Instance"] = hit, ["Position"] = hitPos, ["Normal"] = new Vec3Val(0, 1, 0), ["Material"] = new EnumVal(256), ["Distance"] = (double)Vector3.Distance(new(origin.X, origin.Y, origin.Z), new(hitPos.X, hitPos.Y, hitPos.Z)) });
                }
                else
                {
                    results.Add(hit);
                    results.Add(hitPos);
                }
                return true;
            }
        }
        return false;
    }

    SInst? Raycast(Vec3Val origin, Vec3Val dir, out Vec3Val hitPos)
    {
        var o = new Vector3(origin.X, origin.Y, origin.Z);
        var d = new Vector3(dir.X, dir.Y, dir.Z);
        float len = MathF.Min(d.Length(), 5000f);
        hitPos = new Vec3Val(o.X + d.X, o.Y + d.Y, o.Z + d.Z);
        if (_physics is null || len < 1e-4f) return null;
        var u = Vector3.Normalize(d);
        var found = new List<uint>();
        for (float t = 0; t <= len; t += 1f)
        {
            var p = o + u * t;
            found.Clear();
            _physics.QueryOverlaps(p, new Vector3(0.05f), Quaternion.Identity, 0, found);
            foreach (uint id in found)
            {
                if (_insts.TryGetValue(id, out var x))
                {
                    hitPos = new Vec3Val(p.X, p.Y, p.Z);
                    return x;
                }
            }
        }
        return null;
    }

    CFrameVal GetPivot(SInst x)
    {
        if (IsBasePart(x)) return GetCFrame(x);
        if (x.Data.Props.GetValueOrDefault("PrimaryPart") is uint pp && _insts.TryGetValue(pp, out var prim)) return GetCFrame(prim);
        var first = Descendants(x).FirstOrDefault(IsBasePart);
        return first is null ? new CFrameVal(0, 0, 0) : GetCFrame(first);
    }

    void TranslateModel(SInst x, Vector3 by)
    {
        foreach (var p in IsBasePart(x) ? [x] : Descendants(x).Where(IsBasePart).ToList())
        {
            var c = GetCFrame(p);
            SetPose(p, Cf.WithPos(c, c.X + by.X, c.Y + by.Y, c.Z + by.Z));
        }
    }

    void PivotTo(SInst x, CFrameVal to)
    {
        var from = GetPivot(x);
        var delta = Cf.Mul(to, Cf.Inv(from));
        foreach (var p in IsBasePart(x) ? [x] : Descendants(x).Where(IsBasePart).ToList())
            SetPose(p, Cf.Mul(delta, GetCFrame(p)));
    }

    /// <summary>Classic MakeJoints: a part resting on anchored geometry (or on parts already joined to it) becomes
    /// part of that static assembly, which for this server means it is anchored in place.</summary>
    void MakeJoints(List<SInst> parts)
    {
        if (_physics is null) return;
        var scratch = new List<uint>();
        foreach (var x in parts)
        {
            if (!InWorkspace(x) || GetBool(x, "Anchored", false)) continue;
            var cf = GetCFrame(x);
            var s = x.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
            var (pos, rot) = PhysicsCodec.FromCFrame(cf);
            scratch.Clear();
            _physics.QueryOverlaps(pos, new Vector3(s.X, s.Y, s.Z) * 0.5f + new Vector3(0.1f), rot, x.Id, scratch);
            bool grounded = scratch.Any(id => !_physics.HasBody(id) && _insts.TryGetValue(id, out var h) && h.CharHrp == 0);
            if (!grounded)
            {
                var me = new Vector3(cf.X, cf.Y, cf.Z);
                var half = new Vector3(s.X, s.Y, s.Z) * 0.5f + new Vector3(0.1f);
                foreach (var other in _anchoredRuntimeParts)
                {
                    if (other == x || other.Destroyed || !InWorkspace(other)) continue;
                    var oc = GetCFrame(other);
                    var os = other.Data.Props.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2);
                    var oh = new Vector3(os.X, os.Y, os.Z) * 0.5f;
                    var op = new Vector3(oc.X, oc.Y, oc.Z);
                    if (MathF.Abs(me.X - op.X) <= half.X + oh.X && MathF.Abs(me.Y - op.Y) <= half.Y + oh.Y && MathF.Abs(me.Z - op.Z) <= half.Z + oh.Z)
                    {
                        grounded = true;
                        break;
                    }
                }
            }
            if (!grounded) continue;
            SetProp(x, "Anchored", true);
            _anchoredRuntimeParts.Add(x);
        }
        _anchoredRuntimeParts.RemoveWhere(p => p.Destroyed);
    }

    readonly HashSet<SInst> _anchoredRuntimeParts = new();

    /// <summary>Explosion parented into the Workspace: damage, Hit events, a push on loose parts and a short flash.</summary>
    void Explode(SInst e)
    {
        var pos = e.Data.Props.GetValueOrDefault("Position") as Vec3Val ?? new Vec3Val(0, 0, 0);
        float radius = GetFloat(e, "BlastRadius", 4);
        float pressure = GetFloat(e, "BlastPressure", 500000);
        float jointPct = GetFloat(e, "DestroyJointRadiusPercent", 1);
        var center = new Vector3(pos.X, pos.Y, pos.Z);
        var hits = new List<uint>();
        _physics?.QueryOverlaps(center, new Vector3(radius), Quaternion.Identity, 0, hits);

        // characters: the physics body is the HumanoidRootPart
        foreach (var hrp in _insts.Values.Where(i => i.Name == "HumanoidRootPart" && i.Parent is not null).ToList())
        {
            var hc = GetCFrame(hrp);
            float dist = Vector3.Distance(center, new Vector3(hc.X, hc.Y, hc.Z));
            if (dist > radius + 2) continue;
            var model = hrp.Parent!;
            foreach (var limb in model.Children.Where(IsBasePart).ToList()) Fire(e, "Hit", limb, (double)dist);
            if (dist <= radius * jointPct && model.Children.FirstOrDefault(c => c.ClassName == "Humanoid") is { } hum
                && !model.Children.Any(c => c.ClassName == "ForceField"))
                SetProp(hum, "Health", 0.0);
        }
        foreach (uint id in hits)
        {
            if (!_insts.TryGetValue(id, out var part) || part.CharHrp != 0 || part.Name == "HumanoidRootPart") continue;
            var pc = GetCFrame(part);
            var pp = new Vector3(pc.X, pc.Y, pc.Z);
            float dist = Vector3.Distance(center, pp);
            Fire(e, "Hit", part, (double)dist);
            if (part.HasBody && pressure > 0)
            {
                var dir = dist < 0.01f ? Vector3.UnitY : Vector3.Normalize(pp - center);
                GetProp(part, "Velocity", out var cur);
                var c = cur as Vec3Val ?? new Vec3Val(0, 0, 0);
                var push = dir * MathF.Min(200f, pressure / 5000f);
                SetProp(part, "Velocity", new Vec3Val(c.X + push.X, c.Y + push.Y, c.Z + push.Z));
            }
        }

        if (GetBool(e, "Visible", true))
        {
            var flash = NewInstance("Part");
            var P = flash.Data.Props;
            P["Name"] = "Explosion";
            P["Anchored"] = true;
            P["CanCollide"] = false;
            P["CanTouch"] = false;
            P["shape"] = 0;
            P["Material"] = 288;
            P["Transparency"] = 0.35f;
            P["Color3uint8"] = new Color3u8Val(255, 140, 30);
            P["TopSurface"] = 0;
            P["BottomSurface"] = 0;
            float d = MathF.Max(1f, radius * 2);
            P["size"] = new Vec3Val(d, d, d);
            P["CFrame"] = new CFrameVal(pos.X, pos.Y, pos.Z);
            if (Service("Workspace") is { } ws) SetParent(flash, ws);
            _timers.Add((_clock.Elapsed.TotalSeconds + 0.35, () => { if (!flash.Destroyed) Destroy(flash); }));
        }
        _timers.Add((_clock.Elapsed.TotalSeconds + 0.1, () => { if (!e.Destroyed) Destroy(e); }));
    }

    readonly List<(double At, Action Run)> _timers = new();

    void RunTimers()
    {
        if (_timers.Count == 0) return;
        double now = _clock.Elapsed.TotalSeconds;
        var due = _timers.Where(t => t.At <= now).ToList();
        _timers.RemoveAll(t => t.At <= now);
        foreach (var t in due)
        {
            try { t.Run(); } catch (Exception ex) { Log.Warn($"ScriptRuntime: timer error: {ex.Message}"); }
        }
    }
}
