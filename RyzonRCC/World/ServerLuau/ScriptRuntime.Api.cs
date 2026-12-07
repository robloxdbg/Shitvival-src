using System.Globalization;
using System.Numerics;
using System.Text;
using RyzonRCC.Protocol;

namespace RyzonRCC.World.ServerLuau;

public sealed partial class ScriptRuntime
{
    static readonly (string Name, int Id)[] NativeNames =
    [
        ("game", 1), ("cls", 2), ("name", 3), ("fullname", 4), ("parent", 5), ("setparent", 6), ("children", 7),
        ("find", 8), ("isa", 9), ("new", 10), ("clone", 11), ("destroy", 12), ("get", 13), ("set", 14),
        ("listen", 15), ("service", 16), ("call", 17), ("log", 18), ("loadscript", 19), ("fire", 20),
        ("invokereply", 21), ("bc", 22), ("epoch", 23), ("players", 24), ("dataread", 25), ("datawrite", 26),
        ("username", 27), ("userid", 28), ("badgeaward", 29), ("badgehas", 30), ("badgeinfo", 31), ("filtertext", 32),
        ("state", 33), ("invokeclient", 34), ("savedtagged", 35),
    ];

    static readonly Dictionary<string, string[]> ClassBases = new(StringComparer.Ordinal)
    {
        ["BasePart"] = ["Part", "WedgePart", "CornerWedgePart", "TrussPart", "Seat", "SpawnLocation", "MeshPart", "UnionOperation", "VehicleSeat", "Terrain"],
        ["PVInstance"] = ["Model", "Part", "WedgePart", "CornerWedgePart", "TrussPart", "Seat", "SpawnLocation", "MeshPart", "UnionOperation", "VehicleSeat", "Workspace"],
        ["Model"] = ["Model", "Workspace"],
        ["FormFactorPart"] = ["Part", "WedgePart", "CornerWedgePart", "SpawnLocation"],
        ["ValueBase"] = ["StringValue", "IntValue", "NumberValue", "BoolValue", "ObjectValue", "Color3Value", "Vector3Value", "CFrameValue", "BrickColorValue", "RayValue"],
        ["JointInstance"] = ["Weld", "Snap", "Motor6D", "Motor", "ManualWeld", "Glue", "Rotate"],
        ["LuaSourceContainer"] = ["Script", "LocalScript", "ModuleScript"],
        ["BaseScript"] = ["Script", "LocalScript"],
        ["Script"] = ["Script", "LocalScript"],
        ["BackpackItem"] = ["Tool", "HopperBin"],
        ["Light"] = ["PointLight", "SpotLight", "SurfaceLight"],
        ["GuiObject"] = ["Frame", "ScrollingFrame", "TextLabel", "TextButton", "TextBox", "ImageLabel", "ImageButton", "ViewportFrame"],
        ["LayerCollector"] = ["ScreenGui", "BillboardGui", "SurfaceGui"],
        ["BodyMover"] = ["BodyVelocity", "BodyPosition", "BodyGyro", "BodyForce", "BodyThrust", "BodyAngularVelocity", "RocketPropulsion"],
        ["DataModelMesh"] = ["SpecialMesh", "BlockMesh", "CylinderMesh"],
        ["FaceInstance"] = ["Decal", "Texture"],
        ["Clothing"] = ["Shirt", "Pants"],
        ["Constraint"] = ["RopeConstraint", "RodConstraint", "WeldConstraint"],
    };

    // ---- host callback ------------------------------------------------------------------------------------------

    static int OnHostCall(IntPtr L, int fn)
    {
        var rt = _current;
        if (rt is null) return 0;
        try
        {
            LuauNative.lua_checkstack(L, 40);
            return rt.HostCall(L, fn);
        }
        catch (Exception ex)
        {
            LuauNative.PushStr(L, ex is InvalidOperationException or ArgumentException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}");
            return -1;
        }
    }

    SInst? Arg(IntPtr L, int i)
    {
        if (LuauNative.lua_type(L, i) != LuauNative.TNUMBER) return null;
        return _insts.GetValueOrDefault((uint)LuauNative.ToNum(L, i));
    }

    SInst ArgX(IntPtr L, int i) => Arg(L, i) ?? throw new InvalidOperationException("Instance is not available (destroyed)");

    string ArgS(IntPtr L, int i) => LuauNative.ToStr(L, i) ?? "";

    static void PushId(IntPtr L, SInst? x)
    {
        if (x is null || x.Destroyed) LuauNative.lua_pushnil(L);
        else LuauNative.lua_pushnumber(L, x.Id);
    }

    int HostCall(IntPtr L, int fn)
    {
        switch (fn)
        {
            case 1: LuauNative.lua_pushnumber(L, GameId); return 1;
            case 2: LuauNative.PushStr(L, ArgX(L, 1).ClassName); return 1;
            case 3: { var x = Arg(L, 1); LuauNative.PushStr(L, x?.Name ?? "<destroyed>"); return 1; }
            case 4: { var x = Arg(L, 1); LuauNative.PushStr(L, x is null ? "<destroyed>" : FullName(x)); return 1; }
            case 5: PushId(L, Arg(L, 1)?.Parent is { } par && par != _game ? par : (Arg(L, 1)?.Parent == _game ? _game : null)); return 1;
            case 6:
            {
                var x = ArgX(L, 1);
                var p = LuauNative.lua_type(L, 2) == LuauNative.TNIL ? null : ArgX(L, 2);
                if (p == _game && !x.IsService) throw new InvalidOperationException("Cannot parent to the DataModel");
                SetParent(x, p);
                return 0;
            }
            case 7:
            {
                var x = Arg(L, 1);
                var kids = x?.Children ?? new List<SInst>();
                LuauNative.lua_createtable(L, kids.Count, 0);
                int i = 1;
                foreach (var c in kids)
                {
                    if (c.Destroyed) continue;
                    LuauNative.lua_pushnumber(L, c.Id);
                    LuauNative.lua_rawseti(L, -2, i++);
                }
                return 1;
            }
            case 8:
            {
                var x = Arg(L, 1);
                string name = ArgS(L, 2);
                bool rec = LuauNative.ToBool(L, 3);
                PushId(L, x is null ? null : FindChild(x, name, rec));
                return 1;
            }
            case 9: { var x = Arg(L, 1); LuauNative.lua_pushboolean(L, x is not null && IsA(x, ArgS(L, 2)) ? 1 : 0); return 1; }
            case 10:
            {
                string cls = ArgS(L, 1);
                if (cls is "DataModel" or "Workspace" or "Players" || string.IsNullOrWhiteSpace(cls))
                    throw new InvalidOperationException($"Unable to create an Instance of type \"{cls}\"");
                LuauNative.lua_pushnumber(L, NewInstance(cls).Id);
                return 1;
            }
            case 11:
            {
                var x = ArgX(L, 1);
                if (x.IsService || (x.Data.Props.TryGetValue("Archivable", out var a) && a is false)) { LuauNative.lua_pushnil(L); return 1; }
                LuauNative.lua_pushnumber(L, CloneTree(x).Id);
                return 1;
            }
            case 12: { var x = Arg(L, 1); if (x is not null) Destroy(x); return 0; }
            case 13:
            {
                var x = Arg(L, 1);
                if (x is null) { LuauNative.lua_pushboolean(L, 0); return 1; }
                string prop = ArgS(L, 2);
                if (prop == "ServerAttributes") { LuauNative.lua_pushboolean(L, 1); return 1 + PushVal(L, SavedAttributes(x)); }
                if (prop == "ServerTags") { LuauNative.lua_pushboolean(L, 1); return 1 + PushVal(L, x.Data.Props.GetValueOrDefault("SavedTags") as string ?? ""); }
                if (!GetProp(x, prop, out var v)) { LuauNative.lua_pushboolean(L, 0); return 1; }
                LuauNative.lua_pushboolean(L, 1);
                return 1 + PushVal(L, v);
            }
            case 14:
            {
                var x = ArgX(L, 1);
                string key = ArgS(L, 2);
                int i = 3;
                var v = ReadVal(L, ref i);
                if (x.ClassName == "Lighting" && key is "ClockTime" or "TimeOfDay") { SetClock(x, key, v); return 0; }
                SetProp(x, key, v);
                if (CarriedByBridge(x, key)) SetState(x, "p", key, v);
                return 0;
            }
            case 15:
            {
                var x = Arg(L, 1);
                if (x is null) return 0;
                string ev = ArgS(L, 2);
                _listen.Add((x.Id, ev));
                if (ev is "Touched" or "TouchEnded" && IsBasePart(x)) _touchWatch.Add(x.Id);
                return 0;
            }
            case 16: PushId(L, Service(ArgS(L, 1))); return 1;
            case 17:
            {
                var x = ArgX(L, 1);
                string method = ArgS(L, 2);
                var args = new List<object?>();
                int i = 3, top = LuauNative.lua_gettop(L);
                while (i <= top) args.Add(ReadVal(L, ref i));
                if (!CallMethod(x, method, args, out var results))
                {
                    LuauNative.PushStr(L, "nomethod");
                    return 1;
                }
                LuauNative.PushStr(L, "ok");
                int n = 1;
                foreach (var r in results) n += PushVal(L, r);
                return n;
            }
            case 18:
            {
                int level = (int)LuauNative.ToNum(L, 1);
                string msg = ArgS(L, 2);
                if (level >= 2) Log.Warn("[Script] " + msg);
                else if (level == 1) Log.Warn("[Script] " + msg);
                else Log.Info("[Script] " + msg);
                return 0;
            }
            case 19:
            {
                var x = ArgX(L, 1);
                string src = x.Data.Props.GetValueOrDefault("Source") as string ?? x.Data.Props.GetValueOrDefault("ServerSource") as string ?? "";
                if (LuauNative.LoadChunk(L, "=" + FullName(x), src, 2)) return 1;
                string err = LuauNative.ToStr(L, -1) ?? "compile error";
                LuauNative.lua_settop(L, -2);
                LuauNative.lua_pushnil(L);
                LuauNative.PushStr(L, err);
                return 2;
            }
            case 20:
            {
                var remote = ArgX(L, 1);
                uint playerId = (uint)LuauNative.ToNum(L, 2);
                var vals = new List<object?>();
                int i = 3, top = LuauNative.lua_gettop(L);
                while (i <= top) vals.Add(ReadVal(L, ref i));
                foreach (var (peer, pj) in _peers)
                {
                    if (playerId != 0 && pj.PlayerId != playerId) continue;
                    WriteRemoteEvent(remote, peer, "OnClientEvent", w => WriteTuple(w, peer, vals));
                }
                return 0;
            }
            case 21:
            {
                var remote = ArgX(L, 1);
                byte peer = (byte)LuauNative.ToNum(L, 2);
                int inv = (int)LuauNative.ToNum(L, 3);
                bool ok = LuauNative.ToBool(L, 4);
                if (ok)
                {
                    var vals = new List<object?>();
                    int i = 5, top = LuauNative.lua_gettop(L);
                    while (i <= top) vals.Add(ReadVal(L, ref i));
                    WriteRemoteEvent(remote, peer, "RemoteOnInvokeSuccess", w =>
                    {
                        Replicator.WriteTypedValue(w, PropType.Int, inv);
                        WriteTuple(w, peer, vals);
                    });
                }
                else
                {
                    string msg = ArgS(L, 5);
                    WriteRemoteEvent(remote, peer, "RemoteOnInvokeError", w =>
                    {
                        Replicator.WriteTypedValue(w, PropType.Int, inv);
                        Replicator.WriteTypedValue(w, PropType.String, msg);
                    });
                }
                return 0;
            }
            case 22:
            {
                string mode = ArgS(L, 1);
                int n = mode switch
                {
                    "n" => BrickColors.IsKnown((int)LuauNative.ToNum(L, 2)) ? (int)LuauNative.ToNum(L, 2) : 194,
                    "s" => BrickColors.FromName(ArgS(L, 2)),
                    "c" => NearestFromFloats(LuauNative.ToNum(L, 2), LuauNative.ToNum(L, 3), LuauNative.ToNum(L, 4)),
                    "p" => BrickColors.PaletteAt((int)LuauNative.ToNum(L, 2)),
                    _ => BrickColors.Random(),
                };
                var (r, g, b) = BrickColors.ToRgb(n);
                LuauNative.lua_pushnumber(L, n);
                LuauNative.PushStr(L, BrickColors.NameOf(n));
                LuauNative.lua_pushnumber(L, r / 255.0);
                LuauNative.lua_pushnumber(L, g / 255.0);
                LuauNative.lua_pushnumber(L, b / 255.0);
                return 5;
            }
            case 23: LuauNative.lua_pushnumber(L, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0); return 1;
            case 24:
            {
                var players = _peers.Values.Select(p => _insts.GetValueOrDefault(p.PlayerId)).Where(p => p is not null).ToList();
                LuauNative.lua_createtable(L, players.Count, 0);
                int i = 1;
                foreach (var pl in players)
                {
                    LuauNative.lua_pushnumber(L, pl!.Id);
                    LuauNative.lua_rawseti(L, -2, i++);
                }
                return 1;
            }
            case 25:
            {
                var file = DataFile(ArgS(L, 1));
                if (file is null || !File.Exists(file)) { LuauNative.lua_pushnil(L); return 1; }
                LuauNative.PushStr(L, File.ReadAllText(file));
                return 1;
            }
            case 26:
            {
                var file = DataFile(ArgS(L, 1));
                if (file is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllText(file + ".tmp", ArgS(L, 2), new UTF8Encoding(false));
                    File.Move(file + ".tmp", file, true);   // never leaves a half-written store
                }
                LuauNative.lua_pushboolean(L, file is null ? 0 : 1);
                return 1;
            }
            case 27:
            {
                var name = UserLookup.NameOf((long)LuauNative.ToNum(L, 1));
                if (name is null) LuauNative.lua_pushnil(L); else LuauNative.PushStr(L, name);
                return 1;
            }
            case 29:
            {
                long uid = (long)LuauNative.ToNum(L, 1), bid = (long)LuauNative.ToNum(L, 2);
                var (awarded, message, error) = Badges.Award(uid, bid);
                if (awarded)
                    foreach (var pj in _peers.Values) pj.Rep.SendBadgeAwarded(message ?? "", uid, bid);
                LuauNative.lua_pushboolean(L, awarded ? 1 : 0);
                if (error is null) LuauNative.lua_pushnil(L); else LuauNative.PushStr(L, error);
                return 2;
            }
            case 30:
            {
                var has = Badges.Has((long)LuauNative.ToNum(L, 1), (long)LuauNative.ToNum(L, 2));
                if (has is null) LuauNative.lua_pushnil(L); else LuauNative.lua_pushboolean(L, has.Value ? 1 : 0);
                return 1;
            }
            case 31:
            {
                var json = Badges.Info((long)LuauNative.ToNum(L, 1));
                if (json is null) LuauNative.lua_pushnil(L); else LuauNative.PushStr(L, json);
                return 1;
            }
            case 32:
                LuauNative.PushStr(L, ChatFilter.Apply(ArgS(L, 1)));
                return 1;
            case 33:
            {
                var x = Arg(L, 1);
                if (x is null) return 0;
                string kind = ArgS(L, 2), name = ArgS(L, 3);
                int i = 4;
                SetState(x, kind, name, ReadVal(L, ref i));
                return 0;
            }
            case 34:
            {
                // (remote id, player id, invocation id, arguments...)
                var remote = ArgX(L, 1);
                uint playerId = (uint)LuauNative.ToNum(L, 2);
                int inv = (int)LuauNative.ToNum(L, 3);
                var vals = new List<object?>();
                int i = 4, top = LuauNative.lua_gettop(L);
                while (i <= top) vals.Add(ReadVal(L, ref i));
                bool sent = false;
                foreach (var (peer, pj) in _peers)
                {
                    if (pj.PlayerId != playerId || Wire(remote, peer) == 0) continue;
                    WriteRemoteEvent(remote, peer, "RemoteOnInvokeClient", w =>
                    {
                        Replicator.WriteTypedValue(w, PropType.Int, inv);
                        WriteTuple(w, peer, vals);
                    });
                    sent = true;
                }
                LuauNative.lua_pushboolean(L, sent ? 1 : 0);
                return 1;
            }
            case 35:
            {
                var tagged = _insts.Values.Where(i => !i.Destroyed && i.Data.Props.ContainsKey("SavedTags")).ToList();
                LuauNative.lua_createtable(L, tagged.Count, 0);
                int n = 1;
                foreach (var t in tagged) { LuauNative.lua_pushnumber(L, t.Id); LuauNative.lua_rawseti(L, -2, n++); }
                return 1;
            }
            case 28:
            {
                var id = UserLookup.IdOf(ArgS(L, 1));
                if (id is null) LuauNative.lua_pushnil(L); else LuauNative.lua_pushnumber(L, id.Value);
                return 1;
            }
        }
        return 0;
    }

    /// <summary>The file of one data store, in the folder the website names for this experience (RYZON_DATASTORE_DIR). The name is
    /// two FNV-1a hashes of the store id, the same as the previous game server used, so existing saves are found.</summary>
    static string? DataFile(string store)
    {
        var dir = Environment.GetEnvironmentVariable("RYZON_DATASTORE_DIR");
        if (string.IsNullOrEmpty(dir)) return null;
        ulong a = 14695981039346656037UL, b = 1099511628211UL;
        foreach (var c in Encoding.UTF8.GetBytes(store))
        {
            a = unchecked((a ^ c) * 1099511628211UL);
            b = unchecked((b + c) * 14029467366897019727UL);
        }
        return Path.Combine(dir, $"{a:x16}{b:x16}.json");
    }

    /// <summary>The attributes saved in the place file (AttributesSerialize): count, then name, type byte and value each.
    /// Types this server has no value for end the list, since their length is unknown.</summary>
    static Dictionary<object, object?> SavedAttributes(SInst x)
    {
        var result = new Dictionary<object, object?>();
        if (x.Data.Props.GetValueOrDefault("AttributesSerialize") is not string packed) return result;
        try
        {
            using var r = new BinaryReader(new MemoryStream(Convert.FromBase64String(packed)));
            string Str() => Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
            for (uint n = r.ReadUInt32(); n > 0; n--)
            {
                string name = Str();
                object? v = r.ReadByte() switch
                {
                    0x02 => Str(),
                    0x03 => r.ReadByte() != 0,
                    0x05 => (double)r.ReadSingle(),
                    0x06 => r.ReadDouble(),
                    0x09 => new UDimVal(r.ReadSingle(), r.ReadInt32()),
                    0x0A => new UDim2Val(r.ReadSingle(), r.ReadInt32(), r.ReadSingle(), r.ReadInt32()),
                    0x0E => new BrickColorVal((int)r.ReadUInt32()),
                    0x0F => new Color3Val(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                    0x10 => new Vec2Val(r.ReadSingle(), r.ReadSingle()),
                    0x11 => new Vec3Val(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                    0x14 => SavedCFrame(r),
                    0x21 => SavedFontValue(r),
                    _ => null,
                };
                if (v is null) break;
                result[name] = v;
            }
        }
        catch (Exception e) when (e is FormatException or IOException or ArgumentException) { Log.Warn($"attributes of {x.Name}: {e.Message}"); }
        return result;
    }

    /// <summary>A saved CFrame: position, then a rotation id, or 0 and the nine numbers of the matrix.</summary>
    static object? SavedCFrame(BinaryReader r)
    {
        float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
        if (r.ReadByte() != 0) return null; // the shorthand rotations are not read here
        var m = new float[9];
        for (int i = 0; i < 9; i++) m[i] = r.ReadSingle();
        return new CFrameVal(x, y, z, m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8]);
    }

    /// <summary>A saved Font: weight, style, family and the face it was resolved to. The player's bridge builds it.</summary>
    static object SavedFontValue(BinaryReader r)
    {
        double weight = r.ReadUInt16(), style = r.ReadByte();
        string family = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
        r.ReadBytes(r.ReadInt32());
        return new Dictionary<object, object?> { ["__font"] = new object?[] { family, weight, style } };
    }

    static int NearestFromFloats(double r, double g, double b)
    {
        // accept both 0..1 floats and 0..255 numbers
        double s = r > 1 || g > 1 || b > 1 ? 1 : 255;
        return BrickColors.Nearest((byte)Math.Clamp(r * s, 0, 255), (byte)Math.Clamp(g * s, 0, 255), (byte)Math.Clamp(b * s, 0, 255));
    }

    string FullName(SInst x)
    {
        var parts = new List<string>();
        for (var p = x; p is not null && p != _game; p = p.Parent) parts.Add(p.Name);
        parts.Reverse();
        return string.Join(".", parts);
    }

    SInst? FindChild(SInst x, string name, bool recursive)
    {
        foreach (var c in x.Children)
            if (!c.Destroyed && c.Name == name) return c;
        if (recursive)
            foreach (var c in x.Children)
                if (FindChild(c, name, true) is { } d) return d;
        return null;
    }

    bool IsA(SInst x, string cls)
    {
        if (x.ClassName == cls || cls == "Instance") return true;
        if (ClassBases.TryGetValue(cls, out var subs) && subs.Contains(x.ClassName)) return true;
        if (cls == "ServiceProvider" || cls == "DataModel") return x == _game;
        return false;
    }

    // ---- value marshalling --------------------------------------------------------------------------------------

    int PushVal(IntPtr L, object? v)
    {
        LuauNative.lua_checkstack(L, 20);
        void S(string s) => LuauNative.PushStr(L, s);
        void N(double d) => LuauNative.lua_pushnumber(L, d);
        switch (v)
        {
            case null: S("z"); return 1;
            case bool b: S("b"); LuauNative.lua_pushboolean(L, b ? 1 : 0); return 2;
            case double d: S("n"); N(d); return 2;
            case float f: S("n"); N(f); return 2;
            case int i: S("n"); N(i); return 2;
            case long l: S("n"); N(l); return 2;
            case byte by: S("n"); N(by); return 2;
            case string s: S("s"); S(s); return 2;
            case SInst x:
                if (x.Destroyed && !_insts.ContainsKey(x.Id)) { S("z"); return 1; }
                S("i"); N(x.Id); return 2;
            case Vec3Val v3: S("v3"); N(v3.X); N(v3.Y); N(v3.Z); return 4;
            case CFrameVal c:
                S("cf"); N(c.X); N(c.Y); N(c.Z); N(c.R00); N(c.R01); N(c.R02); N(c.R10); N(c.R11); N(c.R12); N(c.R20); N(c.R21); N(c.R22);
                return 13;
            case Color3Val c3: S("c3"); N(c3.R); N(c3.G); N(c3.B); return 4;
            case Color3u8Val c8: S("c3"); N(c8.R / 255.0); N(c8.G / 255.0); N(c8.B / 255.0); return 4;
            case BrickColorVal bc: S("bc"); N(bc.Number); return 2;
            case Vec2Val v2: S("v2"); N(v2.X); N(v2.Y); return 3;
            case NumberRangeVal range: S("nr"); N(range.Min); N(range.Max); return 3;
            case BufferVal buffer: S("bf"); S(Convert.ToHexString(buffer.Bytes)); return 2;
            case UDim2Val u2: S("u2"); N(u2.XS); N(u2.XO); N(u2.YS); N(u2.YO); return 5;
            case UDimVal u1: S("u1"); N(u1.Scale); N(u1.Offset); return 3;
            case EnumVal e: S("e"); N(e.Value); S(e.Enum ?? ""); return 3;
            case Dictionary<object, object?> t:
            {
                S("t"); N(t.Count);
                int n = 2;
                foreach (var (k, val) in t) { n += PushVal(L, k); n += PushVal(L, val); }
                return n;
            }
            case object?[] arr:
            {
                S("t"); N(arr.Length);
                int n = 2;
                for (int i = 0; i < arr.Length; i++) { n += PushVal(L, (double)(i + 1)); n += PushVal(L, arr[i]); }
                return n;
            }
            default: S("z"); return 1;
        }
    }

    object? ReadVal(IntPtr L, ref int i)
    {
        string tag = LuauNative.ToStr(L, i) ?? "z";
        int i0 = i;
        float F(int k) => (float)LuauNative.ToNum(L, i0 + k);
        object? v;
        switch (tag)
        {
            case "b": v = LuauNative.ToBool(L, i + 1); i += 2; return v;
            case "n": v = LuauNative.ToNum(L, i + 1); i += 2; return v;
            case "s": v = LuauNative.ToStr(L, i + 1) ?? ""; i += 2; return v;
            case "i": v = _insts.GetValueOrDefault((uint)LuauNative.ToNum(L, i + 1)); i += 2; return v;
            case "v3": v = new Vec3Val(F(1), F(2), F(3)); i += 4; return v;
            case "v2": v = new Vec2Val(F(1), F(2)); i += 3; return v;
            case "nr": v = new NumberRangeVal(F(1), F(2)); i += 3; return v;
            case "bf": v = new BufferVal(Convert.FromHexString(LuauNative.ToStr(L, i + 1) ?? "")); i += 2; return v;
            case "cf": v = new CFrameVal(F(1), F(2), F(3), F(4), F(5), F(6), F(7), F(8), F(9), F(10), F(11), F(12)); i += 13; return v;
            case "c3": v = new Color3Val(F(1), F(2), F(3)); i += 4; return v;
            case "bc": v = new BrickColorVal((int)LuauNative.ToNum(L, i + 1)); i += 2; return v;
            case "u2": v = new UDim2Val(F(1), (int)F(2), F(3), (int)F(4)); i += 5; return v;
            case "u1": v = new UDimVal(F(1), (int)F(2)); i += 3; return v;
            case "e":
            {
                string? name = LuauNative.ToStr(L, i + 2);
                v = new EnumVal((int)LuauNative.ToNum(L, i + 1), string.IsNullOrEmpty(name) ? null : name); i += 3; return v;
            }
            case "t":
            {
                int count = (int)LuauNative.ToNum(L, i + 1);
                i += 2;
                var t = new Dictionary<object, object?>();
                for (int k = 0; k < count; k++)
                {
                    var key = ReadVal(L, ref i);
                    var val = ReadVal(L, ref i);
                    if (key is not null) t[key] = val;
                }
                return t;
            }
            default: i += 1; return null;
        }
    }

    // ---- properties ---------------------------------------------------------------------------------------------

    static string Cap(string k) => k.Length == 0 ? k : char.ToUpperInvariant(k[0]) + k[1..];

    static double Num(object? v) => v switch
    {
        double d => d, float f => f, int i => i, long l => l, byte b => b, uint u => u, short s => s, bool bo => bo ? 1 : 0,
        string s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0,
        EnumVal e => e.Value, BrickColorVal bc => bc.Number,
        _ => 0,
    };

    bool GetBool(SInst x, string key, bool fallback) =>
        x.Data.Props.TryGetValue(key, out var v) ? v switch { bool b => b, _ => Num(v) != 0 } : fallback;

    int GetInt(SInst x, string key, int fallback) =>
        x.Data.Props.TryGetValue(key, out var v) && v is not null ? (int)Num(v) : fallback;

    float GetFloat(SInst x, string key, float fallback) =>
        x.Data.Props.TryGetValue(key, out var v) && v is not null ? (float)Num(v) : fallback;

    int GetBrickColor(SInst x)
    {
        var P = x.Data.Props;
        if (P.TryGetValue("BrickColor", out var b) && b is not null) return (int)Num(b);
        if (P.TryGetValue("Color3uint8", out var c) && c is Color3u8Val c8) return BrickColors.Nearest(c8.R, c8.G, c8.B);
        return 194;
    }

    object? ToScript(object? v)
    {
        switch (v)
        {
            case null: return null;
            case uint u: return _insts.TryGetValue(u, out var x) ? x : null;
            case int or long or float or double or byte or short: return Num(v);
            case Color3u8Val c8: return new Color3Val(c8.R / 255f, c8.G / 255f, c8.B / 255f);
            case byte[]: return null;
            default: return v;
        }
    }

    bool GetProp(SInst x, string key, out object? v)
    {
        v = null;
        var P = x.Data.Props;
        switch (key)
        {
            case "Name": case "name": v = x.Name; return true;
            case "ClassName": case "className": v = x.ClassName; return true;
            case "Archivable": case "archivable": v = !(P.TryGetValue("Archivable", out var a) && a is false); return true;
        }
        if (x == _game)
        {
            switch (key)
            {
                case "PlaceId": v = (double)_placeId; return true;
                case "GameId": case "CreatorId": case "PlaceVersion": case "CreatorType": v = 0.0; return true;
                case "JobId": v = "ryzon-" + _placeId; return true;
                case "PrivateServerId": case "PrivateServerOwnerId": v = ""; return true;
            }
        }
        if (IsBasePart(x))
        {
            switch (key)
            {
                case "CFrame": case "cframe": case "CoordinateFrame": v = GetCFrame(x); return true;
                case "Position": case "position":
                { var c = GetCFrame(x); v = new Vec3Val(c.X, c.Y, c.Z); return true; }
                case "Rotation": case "Orientation":
                {
                    var c = GetCFrame(x);
                    float ry = MathF.Asin(Math.Clamp(c.R02, -1, 1));
                    v = new Vec3Val(MathF.Atan2(-c.R12, c.R22) * 180 / MathF.PI, ry * 180 / MathF.PI, MathF.Atan2(-c.R01, c.R00) * 180 / MathF.PI);
                    return true;
                }
                case "Size": case "size": v = P.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2); return true;
                case "BrickColor": case "brickColor": v = new BrickColorVal(GetBrickColor(x)); return true;
                case "Color":
                {
                    var c8 = P.GetValueOrDefault("Color3uint8") as Color3u8Val;
                    if (c8 is null) { var (r, g, b) = BrickColors.ToRgb(GetBrickColor(x)); c8 = new Color3u8Val(r, g, b); }
                    v = new Color3Val(c8.R / 255f, c8.G / 255f, c8.B / 255f);
                    return true;
                }
                case "Velocity": case "velocity": case "AssemblyLinearVelocity":
                    if (_physics is not null && (x.HasBody || x.IsWorldPlace) && _physics.TryGetPose(x.Id, out _, out _, out var vel))
                        v = new Vec3Val(vel.X, vel.Y, vel.Z);
                    else v = P.GetValueOrDefault("Velocity") as Vec3Val ?? new Vec3Val(0, 0, 0);
                    return true;
                case "RotVelocity": case "AssemblyAngularVelocity":
                    v = P.GetValueOrDefault("RotVelocity") as Vec3Val ?? new Vec3Val(0, 0, 0); return true;
                case "Shape": case "shape": v = (double)GetInt(x, "shape", 1); return true;
                case "FormFactor": case "formFactor": v = (double)GetInt(x, "formFactorRaw", 1); return true;
                case "Material": v = (double)GetInt(x, "Material", 256); return true;
                case "Transparency": case "transparency": v = (double)GetFloat(x, "Transparency", 0); return true;
                case "Reflectance": case "reflectance": v = (double)GetFloat(x, "Reflectance", 0); return true;
                case "Anchored": case "anchored": v = GetBool(x, "Anchored", !x.IsPlace ? false : true); return true;
                case "CanCollide": case "canCollide": v = GetBool(x, "CanCollide", true); return true;
                case "CanTouch": v = GetBool(x, "CanTouch", true); return true;
                case "CanQuery": v = GetBool(x, "CanQuery", true); return true;
                case "Locked": case "locked": v = GetBool(x, "Locked", false); return true;
                case "Massless": v = GetBool(x, "Massless", false); return true;
                case "Elasticity": v = (double)GetFloat(x, "Elasticity", 0.5f); return true;
                case "Friction": v = (double)GetFloat(x, "Friction", 0.3f); return true;
                case "Mass": case "AssemblyMass": { var s = P.GetValueOrDefault("size") as Vec3Val ?? new Vec3Val(4, 1.2f, 2); v = (double)(s.X * s.Y * s.Z * 0.7f); return true; }
                case "TopSurface": v = (double)GetInt(x, "TopSurface", 0); return true;
                case "BottomSurface": v = (double)GetInt(x, "BottomSurface", 0); return true;
                case "FrontSurface": case "BackSurface": case "LeftSurface": case "RightSurface": v = (double)GetInt(x, key, 0); return true;
            }
        }
        switch (x.ClassName)
        {
            case "Humanoid":
                switch (key)
                {
                    case "Health": case "health": v = (double)GetFloat(x, "Health_XML", 100); return true;
                    case "MaxHealth": case "maxHealth": v = (double)GetFloat(x, "MaxHealth", 100); return true;
                    case "WalkSpeed": case "walkSpeed": v = (double)GetFloat(x, "WalkSpeed", 16); return true;
                    case "JumpPower": v = (double)GetFloat(x, "JumpPower", 50); return true;
                    case "JumpHeight": v = (double)GetFloat(x, "JumpHeight", 7.2f); return true;
                    case "HipHeight": v = (double)GetFloat(x, "HipHeight", 0); return true;
                    case "TargetPoint": v = x.Extra?.GetValueOrDefault("TargetPoint") as Vec3Val ?? new Vec3Val(0, 0, 0); return true;
                    case "Sit": case "Jump": case "PlatformStand": v = GetBool(x, key, false); return true;
                    case "RigType": v = (double)GetInt(x, "RigType", 0); return true;
                    case "RootPart": v = x.Parent is null ? null : FindChild(x.Parent, "HumanoidRootPart", false); return true;
                    case "Torso": v = x.Parent is null ? null : FindChild(x.Parent, "Torso", false); return true;
                    case "MoveDirection": v = new Vec3Val(0, 0, 0); return true;
                    case "FloorMaterial": v = new EnumVal(256); return true;
                }
                break;
            case "Player":
                switch (key)
                {
                    case "Character": case "character": v = P.TryGetValue("Character", out var ch) ? ToScript(ch) : null; return true;
                    case "UserId": case "userId": v = Num(P.GetValueOrDefault("UserId")); return true;
                    case "Neutral": case "neutral": v = GetBool(x, "Neutral", true); return true;
                    case "TeamColor": case "teamColor": v = new BrickColorVal(GetInt(x, "TeamColor", 194)); return true;
                    case "Team": v = null; return true;
                    case "AccountAge": v = (double)GetInt(x, "AccountAgeReplicate", 0); return true;
                    case "MembershipType": v = new EnumVal(GetInt(x, "MembershipTypeReplicate", 0)); return true;
                    case "HasVerifiedBadge": v = GetBool(x, "HasVerifiedBadge", false); return true;
                    case "DisplayName": v = P.GetValueOrDefault("DisplayName") as string ?? x.Name; return true;
                }
                break;
            case "Lighting":
                if (key is "ClockTime") { v = ClockOf(x); return true; }
                if (key is "TimeOfDay") { v = TimeText(ClockOf(x)); return true; }
                break;
            case "Players":
                if (key is "RespawnTime" && !P.ContainsKey(key)) { v = 5.0; return true; }
                if (key is "CharacterAutoLoads" && !P.ContainsKey(key)) { v = true; return true; }
                if (key is "LocalPlayer" or "localPlayer") { v = null; return true; }
                if (key is "NumPlayers" or "numPlayers") { v = (double)_peers.Count; return true; }
                if (key is "MaxPlayers") { v = 50.0; return true; }
                break;
            case "Sound":
                switch (key)
                {
                    case "SoundId": case "soundId": v = P.GetValueOrDefault("SoundId") as string ?? P.GetValueOrDefault("AudioContent") as string ?? ""; return true;
                    case "Volume": v = (double)GetFloat(x, "Volume", 0.5f); return true;
                    case "Pitch": case "PlaybackSpeed": v = (double)GetFloat(x, "Pitch", 1); return true;
                    case "Looped": v = GetBool(x, "Looped", false); return true;
                    case "Playing": case "IsPlaying": case "isPlaying": v = GetBool(x, "PlayingReplicator", false); return true;
                    case "PlayOnRemove": v = x.Extra?.GetValueOrDefault("PlayOnRemove") is true; return true;
                    case "TimeLength": v = 1.0; return true;
                    case "TimePosition": v = 0.0; return true;
                }
                break;
            case "Tool":
                switch (key)
                {
                    case "Enabled": case "enabled": v = GetBool(x, "Enabled", true); return true;
                    case "RequiresHandle": v = GetBool(x, "RequiresHandle", true); return true;
                    case "CanBeDropped": v = GetBool(x, "CanBeDropped", true); return true;
                    case "Grip": v = P.GetValueOrDefault("Grip") as CFrameVal ?? new CFrameVal(0, 0, 0); return true;
                    case "ToolTip": v = P.GetValueOrDefault("ToolTip") as string ?? ""; return true;
                    case "TextureId": v = P.GetValueOrDefault("TextureId") as string ?? ""; return true;
                }
                break;
            case "Script": case "LocalScript": case "ModuleScript":
                if (key is "Disabled" or "disabled") { v = GetBool(x, "Disabled", false); return true; }
                if (key == "Enabled") { v = !GetBool(x, "Disabled", false); return true; }
                if (key == "Source") { v = P.GetValueOrDefault("Source") as string ?? P.GetValueOrDefault("ServerSource") as string ?? ""; return true; }
                break;
            case "Model":
                if (key is "PrimaryPart" or "primaryPart") { v = P.TryGetValue("PrimaryPart", out var pp) ? ToScript(pp) : null; return true; }
                break;
            case "Workspace":
                if (key is "CurrentCamera") { v = null; return true; }
                if (key is "DistributedGameTime") { v = _clock.Elapsed.TotalSeconds; return true; }
                if (key is "Gravity") { v = (double)(_physics?.Gravity ?? 196.2f); return true; }
                break;
            case "Decal": case "Texture":
                if (key is "Texture" or "texture") { v = P.GetValueOrDefault("Texture") as string ?? P.GetValueOrDefault("TextureContent") as string ?? ""; return true; }
                break;
            case "Explosion":
                switch (key)
                {
                    case "BlastRadius": v = (double)GetFloat(x, "BlastRadius", 4); return true;
                    case "BlastPressure": v = (double)GetFloat(x, "BlastPressure", 500000); return true;
                    case "DestroyJointRadiusPercent": v = (double)GetFloat(x, "DestroyJointRadiusPercent", 1); return true;
                    case "Position": v = P.GetValueOrDefault("Position") as Vec3Val ?? new Vec3Val(0, 0, 0); return true;
                    case "Visible": v = GetBool(x, "Visible", true); return true;
                }
                break;
        }
        if (x.ClassName == "Attachment" && key is "Position" or "Axis" or "SecondaryAxis")
        {
            var at = P.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
            v = key == "Position" ? new Vec3Val(at.X, at.Y, at.Z)
                : key == "Axis" ? new Vec3Val(at.R00, at.R10, at.R20) : new Vec3Val(at.R01, at.R11, at.R21);
            return true;
        }
        if (IsValueBase(x) && key is "Value" or "value")
        {
            if (P.TryGetValue("Value", out var val)) { v = x.ClassName == "BrickColorValue" ? new BrickColorVal((int)Num(val)) : ToScript(val); return true; }
            v = x.ClassName switch
            {
                "StringValue" => "", "IntValue" or "NumberValue" => 0.0, "BoolValue" => false,
                "Vector3Value" => new Vec3Val(0, 0, 0), "CFrameValue" => new CFrameVal(0, 0, 0),
                "Color3Value" => new Color3Val(0, 0, 0), "BrickColorValue" => new BrickColorVal(194), _ => null,
            };
            return true;
        }

        // generic: stored props, then schema defaults
        if (P.TryGetValue(key, out var raw) || P.TryGetValue(Cap(key), out raw))
        {
            // a property saved in the place is a number there; scripts expect its EnumItem
            if (raw is int saved && _schema.TryGet(x.ClassName, out var owner) &&
                (owner.PropByName.TryGetValue(key, out var ep) || owner.PropByName.TryGetValue(Cap(key), out ep)) &&
                ep.Type == PropType.Enum && ep.EnumId is ushort enumId && _schema.EnumName(enumId) is { } enumName)
            {
                v = new EnumVal(saved, enumName);
                return true;
            }
            v = ToScript(raw);
            return true;
        }
        foreach (var (k, val) in P)
        {
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) { v = ToScript(val); return true; }
        }
        if (x.Extra is not null && x.Extra.TryGetValue(key, out var ex)) { v = ex; return true; }
        if (_schema.TryGet(x.ClassName, out var cls) && (cls.PropByName.TryGetValue(key, out var sp) || cls.PropByName.TryGetValue(Cap(key), out sp)))
        {
            v = sp.Type switch
            {
                PropType.Bool => false,
                PropType.String or PropType.CachedName or PropType.ContentId or PropType.Content => "",
                PropType.Vector3 => new Vec3Val(0, 0, 0),
                PropType.CFrame => new CFrameVal(0, 0, 0),
                PropType.Color3 => new Color3Val(1, 1, 1),
                PropType.Ref => null,
                PropType.BrickColor => new BrickColorVal(194),
                _ => 0.0,
            };
            return true;
        }
        return false;
    }

    /// <summary>Lighting's time, kept as hours; a place saves it as the text "HH:MM:SS".</summary>
    double ClockOf(SInst lighting)
    {
        var p = lighting.Data.Props;
        if (p.GetValueOrDefault("ClockTime") is { } hours and not string) return Convert.ToDouble(hours, CultureInfo.InvariantCulture);
        return p.GetValueOrDefault("TimeOfDay") is string text ? HoursOf(text) : 14;
    }

    static double HoursOf(string text)
    {
        var parts = text.Split(':');
        double total = 0, unit = 1;
        foreach (var part in parts.Take(3))
        {
            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) total += n * unit;
            unit /= 60;
        }
        return ((total % 24) + 24) % 24;
    }

    static string TimeText(double hours)
    {
        int seconds = (int)Math.Round(hours * 3600) % 86400;
        return $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";
    }

    void SetClock(SInst lighting, string key, object? v)
    {
        double hours = key == "TimeOfDay" ? HoursOf(v as string ?? "") : ((Num(v) % 24) + 24) % 24;
        lighting.Data.Props["ClockTime"] = (float)hours;
        lighting.Data.Props["TimeOfDay"] = TimeText(hours);
        SetState(lighting, "p", "ClockTime", hours);
        FireChanged(lighting, "ClockTime");
        FireChanged(lighting, "TimeOfDay");
    }

    object ConvertTo(byte type, object? v)
    {
        switch (type)
        {
            case PropType.Bool: return v is bool b ? b : v is not null && Num(v) != 0;
            case PropType.Int: return (int)Num(v);
            case PropType.Int64: return (long)Num(v);
            case PropType.Float: return (float)Num(v);
            case PropType.Double: return Num(v);
            case PropType.Enum: return (int)Num(v);
            case PropType.BrickColor: return v is BrickColorVal bc ? bc.Number : (int)Num(v);
            case PropType.String: case PropType.CachedName: case PropType.ContentId: case PropType.Content: case PropType.BinaryString:
                return v switch { string s => s, double d => d.ToString(CultureInfo.InvariantCulture), null => "", _ => v.ToString() ?? "" };
            case PropType.Vector3: return v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
            case PropType.Vector2: return v as Vec2Val ?? throw new ArgumentException("Vector2 expected");
            case PropType.CFrame: return v as CFrameVal ?? throw new ArgumentException("CFrame expected");
            case PropType.Color3:
                return v switch
                {
                    Color3Val c => c,
                    BrickColorVal bcv => FromBrick(bcv.Number),
                    _ => throw new ArgumentException("Color3 expected"),
                };
            case PropType.Color3uint8:
                return v switch
                {
                    Color3Val c => new Color3u8Val(ToByte(c.R), ToByte(c.G), ToByte(c.B)),
                    BrickColorVal bcv => BrickRgb(bcv.Number),
                    _ => throw new ArgumentException("Color3 expected"),
                };
            case PropType.Ref: return v is SInst x ? x.Id : 0u;
            case PropType.UDim2: return v as UDim2Val ?? throw new ArgumentException("UDim2 expected");
            case PropType.UDim: return v as UDimVal ?? throw new ArgumentException("UDim expected");
            default: return v ?? throw new ArgumentException("value expected");
        }
    }

    static byte ToByte(float f) => (byte)Math.Clamp(MathF.Round(f * 255f), 0, 255);
    static Color3Val FromBrick(int n) { var (r, g, b) = BrickColors.ToRgb(n); return new Color3Val(r / 255f, g / 255f, b / 255f); }
    static Color3u8Val BrickRgb(int n) { var (r, g, b) = BrickColors.ToRgb(n); return new Color3u8Val(r, g, b); }

    object? ToStorageNatural(object? v) => v switch
    {
        SInst x => x.Id,
        BrickColorVal bc => bc.Number,
        EnumVal e => e.Value,
        Dictionary<object, object?> => null,
        _ => v,
    };

    void Store(SInst x, string storageKey, object value, string? changedName = null)
    {
        x.Data.Props[storageKey] = value;
        ReplicateProp(x, storageKey, value);
        FireChanged(x, changedName ?? storageKey);
    }

    void SetProp(SInst x, string key, object? v)
    {
        var P = x.Data.Props;
        switch (key)
        {
            case "Name": case "name":
                Store(x, "Name", v switch { string s => s, null => "", _ => Convert.ToString(v is double d ? (object)d : v, CultureInfo.InvariantCulture) ?? "" }, "Name");
                return;
            case "ClassName": case "className":
                throw new InvalidOperationException("ClassName is read-only");
            case "Archivable": case "archivable":
                P["Archivable"] = v is true; return;
        }
        if (IsBasePart(x))
        {
            switch (key)
            {
                case "CFrame": case "cframe": case "CoordinateFrame":
                    SetPose(x, v as CFrameVal ?? throw new ArgumentException("CFrame expected"));
                    FireChanged(x, "CFrame");
                    return;
                case "Position": case "position":
                {
                    var p = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                    SetPose(x, Cf.WithPos(GetCFrame(x), p.X, p.Y, p.Z));
                    FireChanged(x, "Position");
                    return;
                }
                case "Size": case "size":
                {
                    var s = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                    s = new Vec3Val(MathF.Max(0.05f, s.X), MathF.Max(0.05f, s.Y), MathF.Max(0.05f, s.Z));
                    Store(x, "size", s, "Size");
                    return;
                }
                case "BrickColor": case "brickColor":
                {
                    int n = v is BrickColorVal bc ? bc.Number : (int)Num(v);
                    P["BrickColor"] = n;
                    Store(x, "Color3uint8", BrickRgb(n), "BrickColor");
                    return;
                }
                case "Color":
                {
                    var c = v as Color3Val ?? throw new ArgumentException("Color3 expected");
                    var c8 = new Color3u8Val(ToByte(c.R), ToByte(c.G), ToByte(c.B));
                    P["BrickColor"] = BrickColors.Nearest(c8.R, c8.G, c8.B);
                    Store(x, "Color3uint8", c8, "Color");
                    return;
                }
                case "Velocity": case "velocity": case "AssemblyLinearVelocity":
                {
                    var vel = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                    if (x.HasBody) _physics?.SetBodyPose(x.Id, null, null, new Vector3(vel.X, vel.Y, vel.Z));
                    Store(x, "Velocity", vel, "Velocity");
                    return;
                }
                case "RotVelocity": case "AssemblyAngularVelocity":
                    Store(x, "RotVelocity", v as Vec3Val ?? throw new ArgumentException("Vector3 expected"), "RotVelocity");
                    return;
                case "Shape": case "shape": Store(x, "shape", (int)Num(v), "Shape"); return;
                case "FormFactor": case "formFactor": Store(x, "formFactorRaw", (int)Num(v), "FormFactor"); return;
                case "Anchored": case "anchored":
                {
                    bool an = v is true;
                    Store(x, "Anchored", an, "Anchored");
                    if (an && x.HasBody && _physics is not null)
                    {
                        x.Data.Props["CFrame"] = GetCFrame(x);
                        _physics.RemoveBody(x.Id);
                        x.HasBody = false;
                    }
                    return;
                }
                case "Elasticity": case "Friction":
                    P[key] = (float)Num(v); return;
            }
        }
        switch (x.ClassName)
        {
            case "Humanoid":
                switch (key)
                {
                    case "Health": case "health":
                    {
                        float max = GetFloat(x, "MaxHealth", 100);
                        float old = GetFloat(x, "Health_XML", 100);
                        float h = Math.Clamp((float)Num(v), 0, max);
                        Store(x, "Health_XML", h, "Health");
                        if (h != old) Fire(x, "HealthChanged", (double)h);
                        if (old > 0 && h <= 0)
                        {
                            Fire(x, "Died");
                            foreach (var pj in _peers.Values)
                                if (pj.Rep.IsOwnHumanoid(x.Id)) pj.Rep.ScheduleRespawn();
                        }
                        return;
                    }
                    case "MaxHealth": case "maxHealth": Store(x, "MaxHealth", (float)Num(v), "MaxHealth"); return;
                    case "BreakJointsOnDeath":
                        // a game that turns this off takes the joints apart itself (ragdolls): losing the neck must not kill
                        Store(x, "BreakJointsOnDeath", v is true, "BreakJointsOnDeath");
                        if (v is not true) Store(x, "RequiresNeck", false, "RequiresNeck");
                        return;
                    case "TargetPoint": (x.Extra ??= new())["TargetPoint"] = v as Vec3Val; return;
                    case "Jump": case "Sit": case "PlatformStand":
                        if (_schema.Get("Humanoid").PropByName.ContainsKey(key)) Store(x, key, v is true, key); else P[key] = v is true;
                        return;
                }
                break;
            case "Sound":
                switch (key)
                {
                    case "SoundId": case "soundId":
                    {
                        string id = v as string ?? "";
                        P["SoundId"] = id;
                        Store(x, "AudioContent", string.IsNullOrEmpty(id) ? "" : PlaceLoader.RewriteUrl(id), "SoundId");
                        return;
                    }
                    case "Playing": case "IsPlaying":
                        Store(x, "PlayingReplicator", v is true, "Playing"); return;
                    case "PlayOnRemove": (x.Extra ??= new())["PlayOnRemove"] = v is true; return;
                    case "PlaybackSpeed": Store(x, "Pitch", (float)Num(v), "PlaybackSpeed"); return;
                }
                break;
            case "Attachment":
                // only the CFrame replicates; Position and the two axes are views of it
                if (key is "Position" or "Axis" or "SecondaryAxis")
                {
                    var given = v as Vec3Val ?? throw new ArgumentException("Vector3 expected");
                    var at = P.GetValueOrDefault("CFrame") as CFrameVal ?? new CFrameVal(0, 0, 0);
                    CFrameVal next;
                    if (key == "Position") next = Cf.WithPos(at, given.X, given.Y, given.Z);
                    else
                    {
                        var first = key == "Axis" ? new Vector3(given.X, given.Y, given.Z) : new Vector3(at.R00, at.R10, at.R20);
                        var second = key == "Axis" ? new Vector3(at.R01, at.R11, at.R21) : new Vector3(given.X, given.Y, given.Z);
                        if (first.LengthSquared() < 1e-6f) return;
                        first = Vector3.Normalize(first);
                        second -= first * Vector3.Dot(first, second);
                        if (second.LengthSquared() < 1e-6f) second = MathF.Abs(first.Y) < 0.9f ? Vector3.UnitY - first * first.Y : Vector3.UnitX - first * first.X;
                        second = Vector3.Normalize(second);
                        var third = Vector3.Cross(first, second);
                        next = new CFrameVal(at.X, at.Y, at.Z, first.X, second.X, third.X, first.Y, second.Y, third.Y, first.Z, second.Z, third.Z);
                    }
                    Store(x, "CFrame", next, key);
                    return;
                }
                break;
            case "Tool":
                if (key is "TextureId" or "textureId")
                {
                    string t = v as string ?? "";
                    P["TextureId"] = t;
                    Store(x, "TextureContent", PlaceLoader.RewriteUrl(t), "TextureId");
                    return;
                }
                break;
            case "Decal": case "Texture":
                if (key is "Texture" or "texture")
                {
                    string t = v as string ?? "";
                    P["Texture"] = t;
                    Store(x, "TextureContent", PlaceLoader.RewriteUrl(t), "Texture");
                    return;
                }
                break;
            case "Script":
                if (key is "Disabled" or "disabled" or "Enabled")
                {
                    bool disabled = key == "Enabled" ? v is not true : v is true;
                    P["Disabled"] = disabled;
                    if (disabled) StopScript(x); else TryStartScript(x);
                    FireChanged(x, "Disabled");
                    return;
                }
                if (key == "Source") { P["Source"] = v as string ?? ""; return; }
                break;
            case "Player":
                if (key is "Character" or "character") { Store(x, "Character", v is SInst c ? c.Id : 0u, "Character"); return; }
                if (key is "TeamColor") { P["TeamColor"] = v is BrickColorVal tc ? tc.Number : (int)Num(v); FireChanged(x, "TeamColor"); return; }
                break;
        }

        // generic path: schema property (exact, capitalized, case-insensitive), then whatever is already stored
        string? storage = null;
        SchemaProp? sp = null;
        if (_schema.TryGet(x.ClassName, out var cls))
        {
            if (cls.PropByName.TryGetValue(key, out sp)) storage = key;
            else if (cls.PropByName.TryGetValue(Cap(key), out sp)) storage = Cap(key);
            else
            {
                foreach (var p in cls.Props)
                    if (string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)) { sp = p; storage = p.Name; break; }
            }
        }
        if (sp is not null && storage is not null && !NoReplicateProps.Contains(storage))
        {
            var value = ConvertTo(sp.Type, v);
            x.Data.Props[storage] = value;
            ReplicateProp(x, storage, value);
            if (IsValueBase(x) && storage == "Value")
            {
                if (Listening(x, "Changed")) Enqueue("ev", x.Id, "Changed", v);
                if (Listening(x, "Changed:Value")) Enqueue("ev", x.Id, "Changed:Value");
            }
            else FireChanged(x, storage);
            return;
        }
        storage = P.ContainsKey(key) ? key : P.ContainsKey(Cap(key)) ? Cap(key) : P.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) ?? key;
        if (IsValueBase(x) && storage is "value") storage = "Value";
        var nat = ToStorageNatural(v);
        if (nat is null) P.Remove(storage); else P[storage] = nat;
        if (IsValueBase(x) && storage == "Value")
        {
            if (Listening(x, "Changed")) Enqueue("ev", x.Id, "Changed", v);
            if (Listening(x, "Changed:Value")) Enqueue("ev", x.Id, "Changed:Value");
        }
        else FireChanged(x, storage);
    }
}
