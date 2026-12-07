using System.Text;
using RyzonRCC.Transport;

namespace RyzonRCC.World;

/// <summary>One entry of the JoinDataItemV2 flag=1 source dictionary. Type 0 = plain source (what Studio sends);
/// bytecode entries use <see cref="PlayerScriptsBuilder.BytecodeEntryType"/>.</summary>
public sealed record ScriptSourceEntry(byte[] Key, byte Type, byte[] SourceBytes);

/// <summary>
/// Populates default Roblox 0.712 PlayerScripts (PlayerScriptsLoader, PlayerModule, R6Animate),
/// RobloxReplicatedStorage CoreGui remotes, and TextChatService default channels/configs
/// into PlaceWorld as templates; Replicator clones StarterPlayer scripts into the joining player's
/// PlayerScripts container before GameLoaded.
/// </summary>
public static class PlayerScriptsBuilder
{
    /// <summary>Source-dictionary entry echo-sender byte (0 = server; non-zero is treated as echo sender peerId).</summary>
    public static readonly byte BytecodeEntryType =
        byte.TryParse(Environment.GetEnvironmentVariable("RYZON_BYTECODE_ENTRY_TYPE"), out var t) ? t : (byte)0;

    public static void Populate(PlaceWorld world)
    {
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        int compiled = 0, plain = 0;

        byte[] RegisterSource(string name, string luaSource)
        {
            var bytes = Encoding.UTF8.GetBytes(luaSource);
            byte type = 0;
            if (LuauCompiler.Compile(name, bytes) is { } compiledBytes)
            {
                bytes = compiledBytes;
                type = BytecodeEntryType;
                compiled++;
            }
            else plain++;
            var key = Crypto.Blake2b(bytes, 16);
            var hex = Convert.ToHexString(key);
            if (seenKeys.Add(hex))
                world.ScriptSources.Add(new ScriptSourceEntry(key, type, bytes));
            return key;
        }

        WorldInstance AddInst(string className, string name, uint parentId, Action<WorldInstance>? configure = null)
        {
            var inst = new WorldInstance
            {
                Id = world.AllocId(),
                ClassName = className,
                ParentId = parentId,
            };
            inst.Props["Name"] = name;
            configure?.Invoke(inst);
            world.SystemInstances.Add(inst);
            return inst;
        }

        // Scripts are sent exactly as a real 0.712 server sends them (see the Studio relay captures): only
        // Source, ScriptGuid and Name. isPlayerScript=true makes the client reject the replicated source
        // ("Error: Players.X.PlayerScripts.PlayerScriptsLoader" with no message), so the camera and
        // controls never started; Disabled/RunContext/LinkedSource are left at their defaults.
        WorldInstance AddLocalScript(string name, uint parentId, string source, bool isPlayerScript = false)
        {
            var key = RegisterSource(name, source);
            return AddInst("LocalScript", name, parentId, inst =>
            {
                inst.Props["Source"] = key;
                inst.Props["ScriptGuid"] = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";
                if (isPlayerScript) inst.Props["isPlayerScript"] = true;
            });
        }

        WorldInstance AddModuleScript(string name, uint parentId, string source, bool isPlayerScript = false)
        {
            var key = RegisterSource(name, source);
            return AddInst("ModuleScript", name, parentId, inst =>
            {
                inst.Props["Source"] = key;
                inst.Props["ScriptGuid"] = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";
                if (isPlayerScript) inst.Props["isPlayerScript"] = true;
            });
        }

        // 1. Keep StarterPlayer script trees as templates for per-player cloning during the join.
        if (world.ServiceIds.TryGetValue("StarterPlayer", out uint starterPlayerId))
        {
            var sps = AddInst("StarterPlayerScripts", "StarterPlayerScripts", starterPlayerId);
            AddInst("StarterCharacterScripts", "StarterCharacterScripts", starterPlayerId);

            // Bundle official 0.712 PlayerScripts (PlayerScriptsLoader + PlayerModule + R6Animate) compiled to
            // bytecode (entry.Type = 1) via JoinDataItemV2 flag=1 + flag=3 before Tag(13) GameLoaded.
            if (Environment.GetEnvironmentVariable("RYZON_BUNDLE_PLAYERSCRIPTS") != "0")
            {
                string? scriptsRoot = FindPlayerScriptsDir();
                bool e2eSelfTest = Protocol.DebugFlags.On("RYZON_E2E_SELFTEST");
                if (scriptsRoot is not null)
                {
                    var batchSources = Directory.GetFiles(scriptsRoot, "*.lua", SearchOption.AllDirectories)
                        .Select(File.ReadAllBytes)
                        .Append(Encoding.UTF8.GetBytes(R6AnimateLua));
                    if (e2eSelfTest)
                        batchSources = batchSources.Append(Encoding.UTF8.GetBytes(E2ESelfTestLua));
                    LuauCompiler.PrewarmBatch(batchSources);

                    int loaded = LoadPlayerScriptsTree(scriptsRoot, sps.Id, AddInst, AddLocalScript, AddModuleScript);
                    Log.Info($"PlayerScriptsBuilder: bundled {loaded} official 0.712 PlayerScripts from {scriptsRoot}");
                }
                // R6-compatible default animation assets for walking, jumping, and other Humanoid states.
                AddLocalScript("R6Animate", sps.Id, R6AnimateLua);
        AddLocalScript("RyzonRemoteAnimate", sps.Id, RemoteAnimateLua);
                // Attributes, tags and a few properties have no place in this schema: the server sends them to this script.
                var state = AddLocalScript("RyzonStateBridge", sps.Id, StateBridgeLua);
                AddInst("RemoteEvent", StateBridgeRemoteName, state.Id);
                // Tool activation has no replicated event in this schema, so a bundled LocalScript forwards
                // Tool.Activated/Deactivated (with the mouse hit) to the server-side Luau runtime.
                if (Environment.GetEnvironmentVariable("RYZON_TOOLBRIDGE") != "0")
                {
                    var bridge = AddLocalScript("RyzonToolBridge", sps.Id, ToolBridgeLua);
                    AddInst("RemoteEvent", ToolBridgeRemoteName, bridge.Id);
                }
                if (e2eSelfTest)
                {
                    AddLocalScript("E2ESelfTest", sps.Id, E2ESelfTestLua);
                    Log.Info("PlayerScriptsBuilder: RYZON_E2E_SELFTEST active (bundled E2ESelfTest LocalScript)");
                }

            }
            else
            {
                Log.Info("PlayerScriptsBuilder: StarterPlayerScripts left empty (RYZON_BUNDLE_PLAYERSCRIPTS=0)");
            }
        }

        // 2. RobloxReplicatedStorage: everything Roblox's ServerStarterScript + ServerCoreScripts create on a real
        // server. The InExperience CoreGui waits on these with WaitForChild(name, math.huge).
        if (world.ServiceIds.TryGetValue("RobloxReplicatedStorage", out uint rrsId))
        {
            foreach (var n in new[] { "GetServerVersion", "GetServerChannel", "GetServerType" })
            {
                var rf = AddInst("RemoteFunction", n, rrsId);
                world.RemoteFunctionsById[rf.Id] = n;
            }
            foreach (var n in new[]
            {
                "NewPlayerGroupDetails", "SendPlayerAllGroupDetails", "NewPlayerCanManageDetails",
                "SetPlayerBlockList", "UpdatePlayerBlockList", "SendPlayerBlockList", "UpdateLocalPlayerBlockList",
                "SendPlayerProfileSettings", "RequestPlayerProfileSettings", "UpdatePlayerProfileSettings",
                "ShowPlayerJoinedFriendsToast", "ShowFriendJoinedPlayerToast", "CreateOrJoinParty",
                "ModerateChatSettingUpdated", "CanChatWith", "SetDialogInUse", "OnRagdoll",
                "RequestDeviceCameraOrientationCapability", "RequestDeviceCameraCFrame", "ReferredPlayerJoin",
                "ServerSideBulkPurchaseEvent", "ContactListInvokeIrisInvite", "ContactListIrisInviteTeleport",
                "UpdateCurrentCall",
            })
            {
                var re = AddInst("RemoteEvent", n, rrsId);
                world.RemoteEventsById[re.Id] = n;
                world.RemoteEventIdsByName[n] = re.Id;
            }
            AddInst("UnreliableRemoteEvent", "ReplicateDeviceCameraCFrame", rrsId);
            AddInst("StringValue", "DeathType", rrsId, inst => inst.Props["Value"] = "Classic");
        }

        // 3. TextChatService & Chat service JoinData properties + default channels, commands & configs.
        // Studio sends TextChatService as an instance inside JoinDataItemV2 flag=2 so non-runtime-mutable
        // properties like ChatVersion=TextChatService (1) are applied on initial deserialization.
        if (world.ServiceIds.TryGetValue("Chat", out uint chatSvcId))
        {
            var chatSvcInst = new WorldInstance
            {
                Id = chatSvcId,
                ClassName = "Chat",
                ParentId = 0,
            };
            chatSvcInst.Props["BubbleChatEnabled"] = true;
            chatSvcInst.Props["LoadDefaultChat"] = true;
            world.SystemInstances.Add(chatSvcInst);
        }

        if (world.ServiceIds.TryGetValue("TextChatService", out uint tcsId))
        {
            var tcsInst = new WorldInstance
            {
                Id = tcsId,
                ClassName = "TextChatService",
                ParentId = 0,
            };
            tcsInst.Props["ChatVersion"] = 1; // Enum.ChatVersion.TextChatService
            tcsInst.Props["CreateDefaultTextChannels"] = true;
            tcsInst.Props["CreateDefaultCommands"] = true;
            tcsInst.Props["IsLegacyChatDisabled"] = false;
            world.SystemInstances.Add(tcsInst);

            var textChannels = AddInst("Folder", "TextChannels", tcsId);
            var rbxGeneral = AddInst("TextChannel", "RBXGeneral", textChannels.Id);
            var rbxSystem = AddInst("TextChannel", "RBXSystem", textChannels.Id);
            world.RbxGeneralChannelId = rbxGeneral.Id;
            world.RbxSystemChannelId = rbxSystem.Id;

            var textChatCommands = AddInst("Folder", "TextChatCommands", tcsId);
            foreach (var (cmdName, primary, secondary) in new (string, string, string)[]
            {
                ("RBXClearCommand", "/clear", "/cls"),
                ("RBXConsoleCommand", "/console", ""),
                ("RBXEmoteCommand", "/e", "/emote"),
                ("RBXHelpCommand", "/help", "/?"),
                ("RBXMuteCommand", "/mute", "/m"),
                ("RBXTeamCommand", "/team", "/t"),
                ("RBXUnmuteCommand", "/unmute", "/um"),
                ("RBXVersionCommand", "/version", "/v"),
                ("RBXWhisperCommand", "/whisper", "/w"),
            })
            {
                AddInst("TextChatCommand", cmdName, textChatCommands.Id, inst =>
                {
                    inst.Props["Enabled"] = true;
                    inst.Props["AutocompleteVisible"] = true;
                    inst.Props["PrimaryAlias"] = primary;
                    inst.Props["SecondaryAlias"] = secondary;
                });
            }

            AddInst("ChatWindowConfiguration", "ChatWindowConfiguration", tcsId, inst =>
            {
                inst.Props["Enabled"] = true;
                inst.Props["HeightScale"] = 1.0f;
                inst.Props["WidthScale"] = 1.0f;
            });
            AddInst("ChatInputBarConfiguration", "ChatInputBarConfiguration", tcsId, inst =>
            {
                inst.Props["Enabled"] = true;
                inst.Props["AutocompleteEnabled"] = true;
                inst.Props["TargetTextChannel"] = rbxGeneral.Id;
            });
            AddInst("BubbleChatConfiguration", "BubbleChatConfiguration", tcsId, inst =>
            {
                inst.Props["Enabled"] = true;
                inst.Props["BubbleDuration"] = 15.0f;
            });
        }

        Log.Info($"PlayerScriptsBuilder: {compiled} scripts compiled to bytecode (entry type {BytecodeEntryType}), {plain} sent as source");

        // 4. numExpectedDirectChildren on every parent, as a real server sends it, so the client knows when
        // a container (PlayerModule, CameraModule, ...) has fully arrived.
        var childCounts = new Dictionary<uint, int>();
        foreach (var inst in world.SystemInstances)
            childCounts[inst.ParentId] = childCounts.GetValueOrDefault(inst.ParentId) + 1;
        foreach (var inst in world.SystemInstances)
        {
            if (!inst.Props.ContainsKey("numExpectedDirectChildren") && childCounts.TryGetValue(inst.Id, out int n))
                inst.Props["numExpectedDirectChildren"] = n;
        }
    }

    static string? FindPlayerScriptsDir()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "ExtraContent", "PlayerScripts"),
            Path.Combine(Directory.GetCurrentDirectory(), "ExtraContent", "PlayerScripts"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "ExtraContent", "PlayerScripts"),
        ];
        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (Directory.Exists(full)) return full;
        }
        return null;
    }

    static int LoadPlayerScriptsTree(
        string rootDir,
        uint starterPlayerScriptsId,
        Func<string, string, uint, Action<WorldInstance>?, WorldInstance> addInst,
        Func<string, uint, string, bool, WorldInstance> addLocalScript,
        Func<string, uint, string, bool, WorldInstance> addModuleScript)
    {
        int count = 0;

        // PlayerScriptsLoader.lua -> LocalScript "PlayerScriptsLoader"
        string loaderPath = Path.Combine(rootDir, "PlayerScriptsLoader.lua");
        if (File.Exists(loaderPath))
        {
            addLocalScript("PlayerScriptsLoader", starterPlayerScriptsId, File.ReadAllText(loaderPath), false);
            count++;
        }

        // PlayerModule.module.lua -> ModuleScript "PlayerModule"
        string pmFile = Path.Combine(rootDir, "PlayerModule.module.lua");
        string pmDir = Path.Combine(rootDir, "PlayerModule.module");
        if (File.Exists(pmFile))
        {
            var pm = addModuleScript("PlayerModule", starterPlayerScriptsId, File.ReadAllText(pmFile), false);
            count++;
            if (Directory.Exists(pmDir))
                count += LoadModuleChildren(pmDir, pm.Id, addInst, addModuleScript);
        }

        return count;
    }

    static int LoadModuleChildren(
        string dir,
        uint parentId,
        Func<string, string, uint, Action<WorldInstance>?, WorldInstance> addInst,
        Func<string, uint, string, bool, WorldInstance> addModuleScript)
    {
        int count = 0;
        var createdByName = new Dictionary<string, uint>(StringComparer.Ordinal);

        // First pass: all *.lua files in this directory -> ModuleScript children
        foreach (var file in Directory.GetFiles(dir, "*.lua").OrderBy(f => f, StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (name.EndsWith(".module", StringComparison.OrdinalIgnoreCase))
                name = name[..^".module".Length];
            var mod = addModuleScript(name, parentId, File.ReadAllText(file), false);
            createdByName[name] = mod.Id;
            count++;
        }

        // Second pass: subdirectories attach under matching ModuleScript if one exists, else Folder
        foreach (var sub in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.Ordinal))
        {
            string dirName = Path.GetFileName(sub);
            if (dirName.EndsWith(".module", StringComparison.OrdinalIgnoreCase))
                dirName = dirName[..^".module".Length];

            if (!createdByName.TryGetValue(dirName, out uint subParentId))
            {
                var folder = addInst("Folder", dirName, parentId, null);
                subParentId = folder.Id;
                createdByName[dirName] = subParentId;
            }
            count += LoadModuleChildren(sub, subParentId, addInst, addModuleScript);
        }

        return count;
    }

    public const string StateBridgeRemoteName = "RyzonStateEvent";

    const string StateBridgeLua = """
local tags = game:GetService("CollectionService")
local function apply(update)
	if type(update) ~= "table" or typeof(update.t) ~= "Instance" then return end
	if type(update.v) == "table" and update.v.__udim then update.v = UDim.new(update.v.__udim[1], update.v.__udim[2]) end
	if type(update.v) == "table" and update.v.__font then
		local f, weight = update.v.__font, Enum.FontWeight.Regular
		for _, item in Enum.FontWeight:GetEnumItems() do if item.Value == f[2] then weight = item end end
		pcall(function() update.v = Font.new(f[1], weight, f[3] == 1 and Enum.FontStyle.Italic or Enum.FontStyle.Normal) end)
	end
	local ok, problem = pcall(function()
		if update.k == "a" then update.t:SetAttribute(update.n, update.v)
		elseif update.k == "g" then
			if update.v then tags:AddTag(update.t, update.n) else tags:RemoveTag(update.t, update.n) end
		elseif update.k == "p" then update.t[update.n] = update.v
		elseif update.k == "B" then
			for _, entry in update.v do apply({ t = entry[1], k = entry[2], n = entry[3], v = entry[4] }) end
		elseif update.k == "F" then
			local weights = {}
			for _, item in Enum.FontWeight:GetEnumItems() do weights[item.Value] = item end
			for _, entry in update.v do
				pcall(function()
					local family, weight, style = string.match(entry[2], "^([^|]*)|([^|]*)|([^|]*)$")
					entry[1].FontFace = Font.new(family, weights[tonumber(weight)] or Enum.FontWeight.Regular,
						style == "Italic" and Enum.FontStyle.Italic or Enum.FontStyle.Normal)
				end)
			end
		end
	end)
	if not ok then warn("[RyzonStateBridge] " .. tostring(update.n) .. ": " .. tostring(problem)) end
end
script:WaitForChild("RyzonStateEvent").OnClientEvent:Connect(apply)
""";

    public const string ToolBridgeRemoteName = "RyzonToolEvent";

    const string ToolBridgeLua = """
local Players = game:GetService("Players")
local player = Players.LocalPlayer
local remote = script:WaitForChild("RyzonToolEvent")
local mouse = player:GetMouse()
local hooked = setmetatable({}, { __mode = "k" })

local function hitPosition()
	local ok, hit = pcall(function() return mouse.Hit end)
	if ok and hit then return hit.Position end
	return Vector3.zero
end

local function hook(tool)
	if hooked[tool] or not tool:IsA("Tool") then return end
	hooked[tool] = true
	tool.Activated:Connect(function()
		remote:FireServer(tool, "Activated", hitPosition())
	end)
	tool.Deactivated:Connect(function()
		remote:FireServer(tool, "Deactivated", hitPosition())
	end)
end

local function watch(container)
	if not container then return end
	for _, child in container:GetChildren() do hook(child) end
	container.ChildAdded:Connect(hook)
end

watch(player:WaitForChild("Backpack"))
if player.Character then watch(player.Character) end
player.CharacterAdded:Connect(watch)
player.ChildAdded:Connect(function(child)
	if child:IsA("Backpack") then watch(child) end
end)

-- After a respawn the server sends a new character; point the camera at its humanoid.
local function follow(character)
	if not character then return end
	local humanoid = character:WaitForChild("Humanoid", 10)
	local camera = workspace.CurrentCamera
	if humanoid and camera and camera.CameraSubject ~= humanoid then
		camera.CameraSubject = humanoid
		camera.CameraType = Enum.CameraType.Custom
	end
end
player.CharacterAdded:Connect(follow)
player:GetPropertyChangedSignal("Character"):Connect(function() follow(player.Character) end)
""";

    const string R6AnimateLua = """
local Players = game:GetService("Players")
local RunService = game:GetService("RunService")

local r15AnimationIds = {
	idle = "rbxassetid://507766666",
	walk = "rbxassetid://507777826",
	jump = "rbxassetid://507765000",
	fall = "rbxassetid://507767968",
	climb = "rbxassetid://507765644",
	sit = "rbxassetid://2506281703",
	toolnone = "rbxassetid://507768375",
}

local animationIds = {
	idle = "rbxassetid://180435571",
	walk = "rbxassetid://180426354",
	jump = "rbxassetid://125750702",
	fall = "rbxassetid://180436148",
	climb = "rbxassetid://180436334",
	sit = "rbxassetid://178130996",
	toolnone = "rbxassetid://182393478",
}

-- Seconds airborne without a jump (walking off an edge) before the fall pose shows.
local LEDGE_FALL_DELAY = 0.2
-- Studs below the take-off height before a jump turns into a fall.
local JUMP_FALL_DROP = 2

local function bindCharacter(character)
	local humanoid = character:WaitForChild("Humanoid", 10)
	if not humanoid then return end
	local root = character:WaitForChild("HumanoidRootPart", 10)

	-- The game's own Animate (StarterCharacterScripts) replaces the default, as on Roblox: stand down.
	if character:WaitForChild("Animate", 3) then return end

	local animator = humanoid:WaitForChild("Animator", 10)
	if not animator then
		warn("R6Animate: Humanoid.Animator was not replicated")
		return
	end

	local tracks = {}
	local ids = humanoid.RigType == Enum.HumanoidRigType.R15 and r15AnimationIds or animationIds
	for name, animationId in pairs(ids) do
		local animation = Instance.new("Animation")
		animation.AnimationId = animationId
		local track = animator:LoadAnimation(animation)
		track.Looped = true
		track.Priority = name == "toolnone" and Enum.AnimationPriority.Action or Enum.AnimationPriority.Core
		tracks[name] = track
	end

	local currentTrack
	local currentName
	local seated = false
	local airborne = false
	local jumped = false
	local airTime = 0
	local takeoffY = 0

	local function play(name, speed)
		local nextTrack = tracks[name]
		if not nextTrack then return end
		if currentTrack ~= nextTrack then
			if currentTrack then currentTrack:Stop(0.1) end
			currentTrack = nextTrack
			currentName = name
			currentTrack:Play(0.1)
		end
		if speed then
			currentTrack:AdjustSpeed(math.clamp(speed / 16, 0.5, 1.5))
		end
	end

	local function land()
		airborne = false
		jumped = false
		airTime = 0
	end

	play("idle")
	humanoid.Running:Connect(function(speed)
		if humanoid.Health <= 0 or seated then return end
		local state = humanoid:GetState()
		if state == Enum.HumanoidStateType.Jumping or state == Enum.HumanoidStateType.Freefall then return end
		land()
		if speed > 0.75 then play("walk", speed) else play("idle") end
	end)
	humanoid.Jumping:Connect(function(active)
		if not active then return end
		airborne = true
		jumped = true
		airTime = 0
		takeoffY = root and root.Position.Y or 0
		play("jump")
	end)
	humanoid.FreeFalling:Connect(function(active)
		if active then
			if not airborne then
				airborne = true
				jumped = false
				airTime = 0
				takeoffY = root and root.Position.Y or 0
			end
		end
	end)
	humanoid.StateChanged:Connect(function(_, new)
		if new == Enum.HumanoidStateType.Landed or new == Enum.HumanoidStateType.Running
			or new == Enum.HumanoidStateType.RunningNoPhysics then
			if airborne then
				land()
				play("idle")
			end
		end
	end)
	humanoid.Climbing:Connect(function(speed)
		land()
		seated = false
		play("climb", math.abs(speed))
	end)
	humanoid.Seated:Connect(function(active)
		seated = active
		land()
		if active then play("sit") else play("idle") end
	end)

	-- Only show the fall pose for a real fall: a jump that drops below its take-off height, or
	-- being airborne for a moment after walking off an edge.
	local heartbeat = RunService.Heartbeat:Connect(function(dt)
		if not airborne or seated or humanoid.Health <= 0 then return end
		airTime += dt
		if currentName == "fall" then return end
		local y = root and root.Position.Y or takeoffY
		if jumped then
			if y < takeoffY - JUMP_FALL_DROP then play("fall") end
		elseif airTime >= LEDGE_FALL_DELAY then
			play("fall")
		end
	end)

	-- Hold the arm out while a tool is equipped (classic R6 "toolnone").
	local function refreshTool()
		local tool = character:FindFirstChildOfClass("Tool")
		local hold = tracks.toolnone
		if tool and humanoid.Health > 0 then
			if not hold.IsPlaying then hold:Play(0.1) end
		elseif hold.IsPlaying then
			hold:Stop(0.1)
		end
	end
	character.ChildAdded:Connect(refreshTool)
	character.ChildRemoved:Connect(refreshTool)
	refreshTool()

	humanoid.Died:Connect(function()
		heartbeat:Disconnect()
		if currentTrack then currentTrack:Stop(0.1) end
		tracks.toolnone:Stop(0.1)
	end)
end

local lp = Players.LocalPlayer
if lp then
	if lp.Character then
		task.spawn(bindCharacter, lp.Character)
	end
	lp.CharacterAdded:Connect(bindCharacter)
end
""";

    // This server does not relay Animator tracks, so every client animates the OTHER players' characters itself,
    // from how they move. Its own character is left to R6Animate.
    const string RemoteAnimateLua = """
local Players = game:GetService("Players")
local RunService = game:GetService("RunService")
local me = Players.LocalPlayer

local IDS = { idle = 180435571, walk = 180426354, jump = 125750702, fall = 180436148 }
-- the engine's default R15 Animate set
local IDS_R15 = { idle = 507766666, walk = 507777826, jump = 507765000, fall = 507767968 }
local known = {} -- character -> { tracks, current, last position }

local function load(animator, id, looped)
	local animation = Instance.new("Animation")
	animation.AnimationId = "rbxassetid://" .. id
	local ok, track = pcall(animator.LoadAnimation, animator, animation)
	if not ok then return nil end
	track.Looped = looped
	track.Priority = Enum.AnimationPriority.Core
	return track
end

local function stateOf(character)
	local state = known[character]
	if state then return state end
	local humanoid = character:FindFirstChildOfClass("Humanoid")
	local root = character:FindFirstChild("HumanoidRootPart")
	local animator = humanoid and humanoid:FindFirstChildOfClass("Animator")
	if not (root and animator) then return nil end
	local set = humanoid.RigType == Enum.HumanoidRigType.R15 and IDS_R15 or IDS
	state = { root = root, animator = animator, last = root.Position, speed = 0, climb = 0, tracks = {
		idle = load(animator, set.idle, true), walk = load(animator, set.walk, true),
		jump = load(animator, set.jump, false), fall = load(animator, set.fall, true),
	} }
	known[character] = state
	return state
end

local function show(state, name)
	if state.current == name then return end
	local old = state.current and state.tracks[state.current]
	if old then old:Stop(0.15) end
	state.current = name
	local new = state.tracks[name]
	if new then new:Play(0.15) end
end

RunService.Heartbeat:Connect(function(dt)
	if dt <= 0 then return end
	for _, player in Players:GetPlayers() do
		local character = player ~= me and player.Character
		local state = character and character.Parent and stateOf(character)
		if state and not state.native then
			-- tracks we did not load mean the engine replicates this character's animations: leave it to that
			for _, playing in state.animator:GetPlayingAnimationTracks() do
				local ours = false
				for _, track in state.tracks do if track == playing then ours = true end end
				if not ours then
					state.native = true
					for _, track in state.tracks do track:Stop(0) end
					break
				end
			end
		end
		if state and not state.native then
			local position = state.root.Position
			local moved = (position - state.last) / dt
			state.last = position
			-- positions arrive a few times a frame apart, so smooth before deciding
			local blend = math.min(1, dt * 10)
			state.speed += (Vector3.new(moved.X, 0, moved.Z).Magnitude - state.speed) * blend
			state.climb += (moved.Y - state.climb) * blend
			if state.climb > 8 then show(state, "jump")
			elseif state.climb < -10 then show(state, "fall")
			elseif state.speed > 1.5 then
				show(state, "walk")
				if state.tracks.walk then state.tracks.walk:AdjustSpeed(math.clamp(state.speed / 14.5, 0.4, 2)) end
			else show(state, "idle") end
		end
	end
	for character in known do
		if not character.Parent then known[character] = nil end
	end
end)
""";

    const string E2ESelfTestLua = """
-- Opt-in E2E verification probe (enabled only when RYZON_E2E_SELFTEST=1 or RYZON_E2E_SELFTEST.flag is present)
local Players = game:GetService("Players")
local TextChatService = game:GetService("TextChatService")

task.spawn(function()
	local lp = Players.LocalPlayer
	local char = lp.Character or lp.CharacterAdded:Wait()
	local hrp = char:WaitForChild("HumanoidRootPart", 10)
	local hum = char:WaitForChild("Humanoid", 10)
	task.wait(2)

	local ps = lp:WaitForChild("PlayerScripts", 10)
	local pmMod = ps and ps:FindFirstChild("PlayerModule")
	local okPm, pm = pcall(function() return pmMod and require(pmMod) end)
	local camActive = okPm and pm and pm:GetCameras() ~= nil
	local ctrlActive = okPm and pm and pm:GetControls() ~= nil
	print(string.format("[SELFTEST] PlayerModule ok=%s cameras=%s controls=%s", tostring(okPm), tostring(camActive), tostring(ctrlActive)))

	-- Chat send/receive verification
	TextChatService.MessageReceived:Connect(function(msg)
		print(string.format("[SELFTEST] MessageReceived: text=%q status=%s from=%s",
			tostring(msg.Text), tostring(msg.Status), msg.TextSource and msg.TextSource.Name or "system"))
	end)
	local channels = TextChatService:FindFirstChild("TextChannels")
	local general = channels and channels:FindFirstChild("RBXGeneral")
	local winCfg = TextChatService:FindFirstChildOfClass("ChatWindowConfiguration")
	local barCfg = TextChatService:FindFirstChildOfClass("ChatInputBarConfiguration")
	print(string.format("[SELFTEST] Chat cfg: winEnabled=%s barEnabled=%s target=%s general=%s",
		tostring(winCfg and winCfg.Enabled), tostring(barCfg and barCfg.Enabled),
		tostring(barCfg and barCfg.TargetTextChannel and barCfg.TargetTextChannel.Name), tostring(general ~= nil)))
	if general then
		local okSend, errSend = pcall(function()
			general:SendAsync("Hello RyzonRCC!")
		end)
		print(string.format("[SELFTEST] SendAsync ok=%s err=%s", tostring(okSend), tostring(errSend)))
	end

	-- Movement + Jump + Camera follow verification
	if hrp and hum then
		local p0 = hrp.Position
		local cam0 = workspace.CurrentCamera and workspace.CurrentCamera.CFrame.Position or Vector3.zero
		hum.Jump = true
		local t0 = os.clock()
		while os.clock() - t0 < 1.5 do
			hum:Move(Vector3.new(0, 0, -1), true)
			task.wait(0.05)
		end
		hum:Move(Vector3.zero, true)
		task.wait(0.3)
		local p1 = hrp.Position
		local cam1 = workspace.CurrentCamera and workspace.CurrentCamera.CFrame.Position or Vector3.zero
		print(string.format("[SELFTEST] Move delta=%.2f p0=(%.1f,%.1f,%.1f) p1=(%.1f,%.1f,%.1f) camDelta=%.2f",
			(p1 - p0).Magnitude, p0.X, p0.Y, p0.Z, p1.X, p1.Y, p1.Z, (cam1 - cam0).Magnitude))
	end
end)
""";
}
