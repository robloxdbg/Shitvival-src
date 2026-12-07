-- Server half of the feature test place. Every check runs on its own, so one broken feature does not stop the rest.
local Players = game:GetService("Players")
local ReplicatedStorage = game:GetService("ReplicatedStorage")
local ServerStorage = game:GetService("ServerStorage")

local link = ReplicatedStorage:WaitForChild("TestLink")       -- control and results
local echo = ReplicatedStorage:WaitForChild("TestEcho")       -- remote value types
local report = ReplicatedStorage:WaitForChild("TestReport")   -- client results, for the log

local function say(side, ok, name, detail)
	print(("[TEST %s] %s %s %s"):format(side, ok and "PASS" or "FAIL", name, detail or ""))
end

local watchers = {}
local results = {}
local function tell(player, ...)
	pcall(link.FireClient, link, player, ...)
end
local function record(name, ok, detail)
	table.insert(results, { name, ok, detail })
	say("server", ok, name, detail)
	for player in pairs(watchers) do tell(player, "result", name, ok, detail) end
end

local checks = {}
local function check(name, fn, seconds)
	table.insert(checks, { name, fn, seconds or 10 })
end
local function runCheck(entry)
	local name, fn, seconds = entry[1], entry[2], entry[3]
	local done = false
	task.spawn(function()
		local ok, value = pcall(fn)
		if done then return end
		done = true
		record(name, ok and value == true, (ok and value == true) and "" or tostring(value):sub(1, 140))
	end)
	local waited = 0
	while not done and waited < seconds do waited += task.wait(0.1) end
	if not done then done = true; record(name, false, "never returned") end
end

local function service(name) return game:GetService(name) end
local function temp(class, parent)
	local made = Instance.new(class)
	made.Parent = parent or ServerStorage
	return made
end

-- ---- server features -------------------------------------------------------
check("DataStore: set and get", function()
	local store = service("DataStoreService"):GetDataStore("FeatureTest")
	store:SetAsync("key", { number = 7 })
	return store:GetAsync("key").number == 7
end)
check("DataStore: UpdateAsync", function()
	local store = service("DataStoreService"):GetDataStore("FeatureTest")
	store:SetAsync("u", 1)
	store:UpdateAsync("u", function(old) return old + 1 end)
	return store:GetAsync("u") == 2
end)
check("DataStore: IncrementAsync", function()
	local store = service("DataStoreService"):GetDataStore("FeatureTest")
	store:SetAsync("i", 1)
	store:IncrementAsync("i", 4)
	return store:GetAsync("i") == 5
end)
check("OrderedDataStore pages", function()
	local store = service("DataStoreService"):GetOrderedDataStore("FeatureTestOrdered")
	store:SetAsync("a", 5)
	return #store:GetSortedAsync(false, 10):GetCurrentPage() >= 1
end)
check("MessagingService", function()
	local messaging, got = service("MessagingService"), nil
	messaging:SubscribeAsync("featuretest", function(message) got = message.Data end)
	messaging:PublishAsync("featuretest", "hello")
	task.wait(1.5)
	return got == "hello"
end)
check("MemoryStoreService sorted map", function()
	local map = service("MemoryStoreService"):GetSortedMap("m")
	map:SetAsync("a", 2, 60)
	return map:GetAsync("a") == 2
end)
check("MemoryStoreService queue", function()
	local queue = service("MemoryStoreService"):GetQueue("q")
	queue:AddAsync("v", 60)
	return queue:ReadAsync(1, false, 0)[1] == "v"
end)
check("BadgeService: UserHasBadgeAsync answers", function()
	return type(service("BadgeService"):UserHasBadgeAsync(1, 2)) == "boolean"
end)
check("MarketplaceService: UserOwnsGamePassAsync answers", function()
	return type(service("MarketplaceService"):UserOwnsGamePassAsync(1, 2)) == "boolean"
end)
check("MarketplaceService: GetProductInfo", function()
	return type(service("MarketplaceService"):GetProductInfo(1)) == "table"
end)
check("TeleportService: ReserveServer", function()
	return type(service("TeleportService"):ReserveServer(game.PlaceId)) == "string"
end, 8)
check("PathfindingService: ComputeAsync", function()
	local path = service("PathfindingService"):CreatePath()
	path:ComputeAsync(Vector3.new(-60, 3, 60), Vector3.new(-40, 3, 60))
	return path.Status == Enum.PathStatus.Success and #path:GetWaypoints() > 1
end)
check("PolicyService", function()
	return type(service("PolicyService"):GetPolicyInfoForPlayerAsync(Players:GetPlayers()[1])) == "table"
end)
check("Player:GetRankInGroup", function()
	return type(Players:GetPlayers()[1]:GetRankInGroup(1)) == "number"
end)
check("TextService filter", function()
	local filtered = service("TextService"):FilterStringAsync("hello", Players:GetPlayers()[1].UserId)
	return filtered:GetNonChatStringForBroadcastAsync() == "hello"
end)
check("HttpService: JSON", function()
	local http = service("HttpService")
	return http:JSONDecode(http:JSONEncode({ a = { 1, 2 } })).a[2] == 2
end)
check("HttpService: GenerateGUID", function()
	return #service("HttpService"):GenerateGUID(false) == 36
end)
check("CollectionService: tags", function()
	local folder = temp("Folder")
	service("CollectionService"):AddTag(folder, "ft")
	return service("CollectionService"):HasTag(folder, "ft") and #service("CollectionService"):GetTagged("ft") >= 1
end)
check("CollectionService: added signal", function()
	local got = false
	service("CollectionService"):GetInstanceAddedSignal("ft2"):Connect(function() got = true end)
	service("CollectionService"):AddTag(temp("Folder"), "ft2")
	task.wait(0.2)
	return got
end)
check("TweenService: reaches goal", function()
	local value = temp("NumberValue")
	local tween = service("TweenService"):Create(value, TweenInfo.new(0.3), { Value = 5 })
	tween:Play()
	tween.Completed:Wait()
	return value.Value == 5
end)
check("TweenService: easing style followed", function()
	local value = temp("NumberValue")
	service("TweenService"):Create(value, TweenInfo.new(2, Enum.EasingStyle.Quint, Enum.EasingDirection.In), { Value = 100 }):Play()
	task.wait(1)
	return value.Value < 30 or "halfway value was " .. math.floor(value.Value) .. " (Quint In should be near 3)"
end)
check("Raycast", function()
	local hit = workspace:Raycast(Vector3.new(80, 20, 80), Vector3.new(0, -40, 0))
	return hit ~= nil and hit.Instance.Name == "Baseplate"
end)
check("GetPartBoundsInBox", function()
	-- PaintMe stays where it is; MoveMe has been moved by the time this runs
	local found = workspace:GetPartBoundsInBox(CFrame.new(workspace.PaintMe.Position), Vector3.new(2, 2, 2))
	return #found >= 1
end)
check("Attachment: Position and Axis", function()
	local at = temp("Attachment", workspace.PaintMe)
	at.Position = Vector3.new(0, 1, 0)
	at.Axis = Vector3.new(0, 1, 0)
	return at.Position == Vector3.new(0, 1, 0) and at.Axis:Dot(Vector3.new(0, 1, 0)) > 0.99
end)
check("Humanoid: no neck death once joints stay on death", function()
	local humanoid = temp("Humanoid")
	humanoid.BreakJointsOnDeath = false
	return humanoid.RequiresNeck == false
end)
check("type() of engine values", function()
	local function copy(t)
		local c = table.clone(t)
		for k, v in c do if type(v) == "table" then c[k] = copy(v) end end
		return c
	end
	local c = copy({ face = Enum.NormalId.Front, at = Vector3.new(1, 2, 3), list = { 1 } })
	return type(Vector3.new()) == "vector" and type(Enum.NormalId.Front) == "userdata" and type(CFrame.new()) == "userdata"
		and typeof(Random.new(1)) == "Random"
		and type({}) == "table" and typeof(c.at) == "Vector3" and c.face == Enum.NormalId.Front
end)
check("DateTime", function()
	local d = DateTime.fromUniversalTime(2026, 4, 9)
	return d.UnixTimestamp == 1775692800 and d:ToUniversalTime().Day == 9 and d:ToIsoDate() == "2026-04-09T00:00:00Z"
		and DateTime.fromIsoDate("2026-04-09T00:00:00Z") == d and d:FormatUniversalTime("YYYY-MM-DD", "en-us") == "2026-04-09"
		and DateTime.now().UnixTimestamp > d.UnixTimestamp - 100000000
end)
check("Model: GetScale and ScaleTo", function()
	local model = temp("Model", workspace)
	local a, b = Instance.new("Part"), Instance.new("Part")
	a.Anchored, b.Anchored = true, true
	a.Size, b.Size = Vector3.new(2, 2, 2), Vector3.new(2, 2, 2)
	a.CFrame, b.CFrame = CFrame.new(0, 50, 0), CFrame.new(4, 50, 0)
	a.Parent, b.Parent = model, model
	model.PrimaryPart = a
	model:ScaleTo(2)
	return model:GetScale() == 2 and b.Size.X == 4 and math.abs(b.Position.X - 8) < 0.01
end)
check("Time: server time and DistributedGameTime advance", function()
	local a, b = workspace:GetServerTimeNow(), workspace.DistributedGameTime
	task.wait(1)
	return workspace:GetServerTimeNow() - a > 0.5 and workspace.DistributedGameTime - b > 0.5
end)
check("Lighting: ClockTime and TimeOfDay", function()
	local lighting = service("Lighting")
	local before = lighting.ClockTime
	lighting.ClockTime = 13.5
	local ok = lighting.TimeOfDay == "13:30:00" and math.abs(lighting:GetMinutesAfterMidnight() - 810) < 1
	lighting.ClockTime = before
	return ok
end)
check("CFrame: object space and lerp", function()
	local a = CFrame.new(1, 2, 3) * CFrame.Angles(0, math.pi / 2, 0)
	local rel = a:ToObjectSpace(a * CFrame.new(0, 0, -5))
	return math.abs(rel.Z + 5) < 0.01 and math.abs(a:Lerp(CFrame.new(3, 2, 3), 0.5).X - 2) < 0.01
end)
check("CFrame.lookAt and LookVector", function()
	return CFrame.lookAt(Vector3.new(), Vector3.new(10, 0, 0)).LookVector.X > 0.99
end)
check("Vector3 maths", function()
	local x, y = Vector3.new(1, 0, 0), Vector3.new(0, 1, 0)
	return x:Cross(y).Z == 1 and x:Dot(y) == 0 and (x + y).Magnitude > 1.41 and x:Lerp(y, 0.5).X == 0.5
end)
check("Color3: HSV and hex", function()
	local h = Color3.fromHSV(0, 1, 1):ToHSV()
	return h == 0 and Color3.fromHex("#ff0000").R == 1 and Color3.new(0, 1, 0):ToHex() == "00ff00"
end)
check("TweenService:GetValue", function()
	return math.abs(service("TweenService"):GetValue(0.5, Enum.EasingStyle.Linear, Enum.EasingDirection.Out) - 0.5) < 0.001
end)
check("Random: NextInteger and NextNumber", function()
	local r = Random.new(5)
	local i, n = r:NextInteger(3, 4), r:NextNumber()
	return i >= 3 and i <= 4 and n >= 0 and n < 1
end)
check("RunService: role", function()
	local run = service("RunService")
	return run:IsServer() and not run:IsClient() and run:IsStudio() == false
end)
check("GetPropertyChangedSignal", function()
	local part, hits = temp("Part"), 0
	part:GetPropertyChangedSignal("Transparency"):Connect(function() hits += 1 end)
	part.Transparency = 0.5
	task.wait(0.1)
	return hits == 1
end)
check("WaitForChild with a time-out", function()
	return temp("Folder"):WaitForChild("nobody", 0.2) == nil
end)
check("Model clone keeps its PrimaryPart", function()
	local model = temp("Model")
	local part = Instance.new("Part")
	part.Parent = model
	model.PrimaryPart = part
	local copy = model:Clone()
	return copy.PrimaryPart ~= nil and copy.PrimaryPart ~= part and copy.PrimaryPart.Parent == copy
end)
check("FindFirstAncestor family", function()
	local model = temp("Model", workspace)
	local folder = Instance.new("Folder", model)
	return folder:FindFirstAncestorWhichIsA("Model") == model and folder:FindFirstAncestor(model.Name) == model
		and folder:IsDescendantOf(workspace) and folder:FindFirstAncestorOfClass("Model") == model
end)
check("GetAttributes and SetAttribute types", function()
	local f = temp("Folder")
	f:SetAttribute("v", Vector3.new(1, 2, 3)); f:SetAttribute("c", Color3.new(1, 0, 0)); f:SetAttribute("s", "x")
	local all = f:GetAttributes()
	return all.v.Y == 2 and all.c.R == 1 and all.s == "x"
end)
check("NumberSequence and ColorSequence", function()
	local n = NumberSequence.new(0, 1)
	local c = ColorSequence.new(Color3.new(), Color3.new(1, 1, 1))
	return #n.Keypoints == 2 and n.Keypoints[2].Value == 1 and #c.Keypoints == 2
end)
check("PhysicsService: collision groups", function()
	local physics = service("PhysicsService")
	physics:RegisterCollisionGroup("ftg")
	physics:CollisionGroupSetCollidable("ftg", "ftg", false)
	local part = temp("Part")
	part.CollisionGroup = "ftg"
	return physics:IsCollisionGroupRegistered("ftg") and not physics:CollisionGroupsAreCollidable("ftg", "ftg")
end)
check("table, string and math extensions", function()
	return table.find({ "a", "b" }, "b") == 2 and #string.split("a,b,c", ",") == 3 and math.clamp(5, 0, 1) == 1
		and table.freeze({}) ~= nil and utf8.len("abc") == 3
end)
check("MarketplaceService.ProcessReceipt can be set", function()
	service("MarketplaceService").ProcessReceipt = function() return Enum.ProductPurchaseDecision.NotProcessedYet end
	return true
end)
check("Players service settings", function()
	return type(Players.MaxPlayers) == "number" and type(Players.RespawnTime) == "number" and Players.CharacterAutoLoads == true
end)
check("Debris", function()
	local folder = temp("Folder")
	service("Debris"):AddItem(folder, 0.3)
	task.wait(1)
	return folder.Parent == nil
end)
check("task library", function()
	local order = {}
	task.defer(function() table.insert(order, "defer") end)
	task.delay(0.2, function() table.insert(order, "delay") end)
	task.wait(0.5)
	return #order == 2 and order[1] == "defer"
end)
check("buffer library", function()
	local b = buffer.create(4)
	buffer.writeu32(b, 0, 77)
	return buffer.readu32(b, 0) == 77
end)
check("shared and _G", function()
	shared.ft = 1; _G.ft = 2
	return shared.ft == 1 and _G.ft == 2
end)
check("require a ModuleScript", function()
	return require(ReplicatedStorage.TestModule).answer == 42
end)
check("BindableEvent and BindableFunction", function()
	local event, fn = Instance.new("BindableEvent"), Instance.new("BindableFunction")
	local got
	event.Event:Connect(function(v) got = v end)
	event:Fire(3)
	fn.OnInvoke = function(v) return v * 2 end
	task.wait(0.1)
	return got == 3 and fn:Invoke(4) == 8
end)
check("Attributes and changed signal", function()
	local folder, got = temp("Folder"), false
	folder:GetAttributeChangedSignal("a"):Connect(function() got = true end)
	folder:SetAttribute("a", 1)
	task.wait(0.1)
	return got and folder:GetAttribute("a") == 1
end)
check("Clone and WaitForChild", function()
	local copy = ServerStorage.Template:Clone()
	copy.Parent = ServerStorage
	return copy:WaitForChild("Body", 2) ~= nil
end)
check("Saved enum in the place reads as an enum", function()
	return workspace.Sign.SignGui.Face == Enum.NormalId.Front
end)
check("Physics: unanchored part falls", function()
	local part = temp("Part", workspace)
	part.Position = Vector3.new(-60, 40, -60)
	task.wait(2)
	local y = part.Position.Y
	part:Destroy()
	return y < 30 or "stayed at " .. math.floor(y)
end)
check("Physics: Touched fires", function()
	local floor = temp("Part", workspace)
	floor.Anchored = true; floor.Size = Vector3.new(8, 1, 8); floor.Position = Vector3.new(-80, 10, -80)
	local touched = false
	floor.Touched:Connect(function() touched = true end)
	local ball = temp("Part", workspace)
	ball.Position = Vector3.new(-80, 16, -80)
	task.wait(3)
	floor:Destroy(); ball:Destroy()
	return touched
end)
check("Humanoid: TakeDamage and Died", function()
	local model = temp("Model", workspace)
	local humanoid = temp("Humanoid", model)
	local died = false
	humanoid.Died:Connect(function() died = true end)
	humanoid:TakeDamage(40)
	local after = humanoid.Health
	humanoid:TakeDamage(100)
	task.wait(0.3)
	model:Destroy()
	return (after == 60 and died) or ("health " .. tostring(after) .. ", died " .. tostring(died))
end)
check("RunService.Heartbeat rate", function()
	local count = 0
	local connection = service("RunService").Heartbeat:Connect(function() count += 1 end)
	task.wait(3)
	connection:Disconnect()
	return count > 60 or count .. " in 3 s"
end)

-- ---- things the player has to see -------------------------------------------
local function step(fn)
	task.spawn(function()
		local ok, problem = pcall(fn)
		if not ok then record("server could not set something up", false, tostring(problem):sub(1, 140)) end
	end)
end

local made = nil
local function changeWorld(player)
	step(function() workspace.MoveMe.CFrame = CFrame.new(20, 14, 0) end)
	step(function()
		local picture = Instance.new("Decal")
		picture.Name = "Picture"
		picture.Parent = workspace.PaintMe
		local noise = Instance.new("Sound")
		noise.Name = "Noise"
		noise.Parent = workspace.PaintMe
		task.wait(1)
		picture.Texture = "rbxasset://textures/face.png"
		noise.SoundId = "rbxasset://sounds/uuhhh.mp3"
	end)
	step(function()
		local link = Instance.new("ObjectValue")
		link.Name = "Link"
		link.Value = workspace.PaintMe
		link.Parent = ReplicatedStorage
		local a, b = Instance.new("Attachment"), Instance.new("Attachment")
		a.Name, b.Name = "SocketA", "SocketB"
		a.Parent, b.Parent = workspace.PaintMe, workspace.PaintMe
		local socket = Instance.new("BallSocketConstraint")
		socket.Name = "Socket"
		socket.Attachment0, socket.Attachment1 = a, b
		socket.Parent = workspace.PaintMe
	end)
	step(function()
		workspace.PaintMe.Color = Color3.new(0, 1, 0)
		workspace.PaintMe.Transparency = 0.25
		workspace.PaintMe:SetAttribute("Painted", 3)
	end)
	step(function() workspace.RemoveMe:Destroy() end)
	step(function()
		local character = player.Character or player.CharacterAdded:Wait()
		character:WaitForChild("HumanoidRootPart").CFrame = CFrame.new(-20, 6, -20)
	end)
	step(function() workspace.Sign.SignGui.Words.Text = "changed by the server" end)
	step(function() service("TweenService"):Create(workspace.TweenMe, TweenInfo.new(1), { Position = Vector3.new(38, 24, 0) }):Play() end)
	step(function()
		local part = Instance.new("Part")
		part.Name = "MadePart"
		part.Anchored = true
		part.Size = Vector3.new(2, 6, 2)
		part.CFrame = CFrame.new(8, 6, 20)
		part.Color = Color3.new(1, 0.5, 0)
		part.Material = Enum.Material.Neon
		part:SetAttribute("Kind", "made")
		part.Parent = workspace
		made = part
		step(function() service("CollectionService"):AddTag(part, "featuretest") end)
		step(function()
			local prompt = Instance.new("ProximityPrompt")
			prompt.Name = "MadePrompt"; prompt.ActionText = "Made part: hold E"
			prompt.Parent = part
			prompt.Triggered:Connect(function() record("You: ProximityPrompt on a new part", true, "") end)
		end)
		step(function()
			local billboard = Instance.new("BillboardGui")
			billboard.Name = "MadeBillboard"; billboard.Size = UDim2.new(0, 160, 0, 40); billboard.StudsOffset = Vector3.new(0, 5, 0)
			local words = Instance.new("TextLabel")
			words.Name = "Words"; words.Text = "billboard"; words.Size = UDim2.new(1, 0, 1, 0)
			words.Parent = billboard
			billboard.Parent = part
		end)
	end)
	step(function()
		local model = Instance.new("Model"); model.Name = "MadeModel"
		local folder = Instance.new("Folder"); folder.Name = "Inner"; folder.Parent = model
		local note = Instance.new("StringValue"); note.Name = "Note"; note.Value = "first"; note.Parent = folder
		model.Parent = workspace
		task.delay(2, function() note.Value = "second" end)
	end)
	step(function() local clone = ServerStorage.Template:Clone(); clone.Name = "Cloned"; clone.Parent = workspace end)
	step(function() local light = Instance.new("PointLight"); light.Name = "MadeLight"; light.Range = 30; light.Parent = workspace.LightMe end)
	step(function()
		local particles = Instance.new("ParticleEmitter"); particles.Name = "MadeParticles"; particles.Rate = 5
		particles.Lifetime = NumberRange.new(1, 2); particles.Parent = workspace.LightMe
	end)
	step(function()
		local value = Instance.new("NumberValue"); value.Name = "MadeValue"; value.Value = 41; value.Parent = ReplicatedStorage
		task.delay(2, function() value.Value = 42 end)
	end)
	step(function() game:GetService("Lighting").ClockTime = 6.5 end)
	step(function()
		local fall = Instance.new("Part"); fall.Name = "Faller"; fall.Position = Vector3.new(14, 40, 24); fall.Parent = workspace
	end)
	step(function()
		local team = Instance.new("Team"); team.Name = "Testers"; team.AutoAssignable = false; team.Parent = game:GetService("Teams")
		player.Team = team
	end)
	step(function()
		local stats = Instance.new("Folder"); stats.Name = "leaderstats"
		local coins = Instance.new("IntValue"); coins.Name = "Coins"; coins.Value = 25; coins.Parent = stats
		stats.Parent = player
	end)
	step(function() player:SetAttribute("Ready", true) end)
	step(function()
		local gui = Instance.new("ScreenGui"); gui.Name = "ServerGui"; gui.ResetOnSpawn = false
		local label = Instance.new("TextLabel"); label.Name = "Hello"; label.Text = "hello " .. player.Name
		label.Size = UDim2.new(0, 220, 0, 30); label.Position = UDim2.new(1, -240, 1, -50); label.Parent = gui
		gui.Parent = player:WaitForChild("PlayerGui", 5)
	end)
	step(function()
		local humanoid = player.Character:FindFirstChildOfClass("Humanoid")
		humanoid.WalkSpeed = 24
		humanoid:TakeDamage(10)
	end)
	step(function()
		local late = Instance.new("RemoteEvent"); late.Name = "LateRemote"; late.Parent = ReplicatedStorage
		late.OnServerEvent:Connect(function(who, word, number)
			if word == "ping" and number == 9 then late:FireClient(who, "pong", made) end
		end)
	end)
	step(function()
		local loose = Instance.new("UnreliableRemoteEvent"); loose.Name = "LateUnreliable"; loose.Parent = ReplicatedStorage
		loose.OnServerEvent:Connect(function(who, n) loose:FireClient(who, n) end)
	end)
	-- a part that moves every half second for the endurance check
	step(function()
		local mover = Instance.new("Part"); mover.Name = "Mover"; mover.Anchored = true
		mover.Position = Vector3.new(-14, 6, 24); mover.Parent = workspace
		for i = 1, 600 do
			mover:SetAttribute("Count", i)
			mover.Position = Vector3.new(-14, 6 + (i % 10), 24)
			task.wait(0.5)
		end
	end)
end

-- ---- remotes ----------------------------------------------------------------
echo.OnServerEvent:Connect(function(player, id, value, extra)
	if id == "instance-server-made" then
		echo:FireClient(player, id, value ~= nil and value == made)
	elseif id == "instance-map" then
		echo:FireClient(player, id, value == workspace:FindFirstChild("PaintMe"))
	elseif id == "nil-middle" then
		echo:FireClient(player, id, value == nil and extra == 5)
	else
		echo:FireClient(player, id, typeof(value), value)
	end
end)

local ask = ReplicatedStorage:WaitForChild("TestFunction")
ask.OnServerInvoke = function(player, a, b)
	if a == "table" then return { n = b, list = { 1, 2 } } end
	return a + b, "sum"
end

local started = false
local function runServer()
	for _, entry in ipairs(checks) do runCheck(entry) end
	local passed = 0
	for _, r in ipairs(results) do if r[2] then passed += 1 end end
	print(("[TEST server] SUMMARY %d passed, %d failed"):format(passed, #results - passed))
	for player in pairs(watchers) do tell(player, "serverdone") end
end

link.OnServerEvent:Connect(function(player, what)
	if what == "ping" then tell(player, "pong"); return end
	if what == "askme" then
		local back = ReplicatedStorage:FindFirstChild("TestAsk")
		local ok, answer = pcall(back.InvokeClient, back, player, 20)
		record("RemoteFunction: server asks the player", ok and answer == 21, ok and tostring(answer) or tostring(answer):sub(1, 100))
		return
	end
	if what ~= "start" then return end
	watchers[player] = true
	if started then
		for _, r in ipairs(results) do tell(player, "result", r[1], r[2], r[3]) end
		return
	end
	started = true
	print("[TEST server] started by " .. player.Name)
	changeWorld(player)
	task.spawn(runServer)
end)

report.OnServerEvent:Connect(function(player, name, ok, detail)
	say("client", ok == true, tostring(name), tostring(detail or ""))
end)

step(function() workspace.ClickMe.ClickDetector.MouseClick:Connect(function() record("You: ClickDetector", true, "") end) end)
step(function() workspace.PromptMe.Prompt.Triggered:Connect(function() record("You: ProximityPrompt on a map part", true, "") end) end)
step(function()
	local function hook(player)
		local function tools(container)
			if not container then return end
			local tool = container:FindFirstChild("TestTool")
			if tool then
				tool.Equipped:Connect(function() record("You: server sees the tool equipped", true, "") end)
				tool.Activated:Connect(function() record("You: server sees the tool used", true, "") end)
			end
		end
		task.delay(3, function() tools(player:FindFirstChild("Backpack")) end)
	end
	Players.PlayerAdded:Connect(hook)
end)

-- booted without a player (to check the server half alone)
if ServerStorage:FindFirstChild("AutoRun") then task.delay(3, runServer) end
print("[TEST server] ready, " .. #checks .. " checks")
