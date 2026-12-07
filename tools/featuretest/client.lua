-- Client half of the feature test place: the "Test NOW." button, the checks, and the checklist.
-- The screen is built here first and waits for nothing, so it shows even if the server is badly broken.
local Players = game:GetService("Players")
local ReplicatedStorage = game:GetService("ReplicatedStorage")
local player = Players.LocalPlayer
local playerGui = player:WaitForChild("PlayerGui")

local function make(class, props, parent)
	local object = Instance.new(class)
	for key, value in pairs(props) do object[key] = value end
	object.Parent = parent
	return object
end

local screen = make("ScreenGui", { Name = "FeatureTestGui", ResetOnSpawn = false, DisplayOrder = 50 }, playerGui)
local button = make("TextButton", { Name = "TestNow", Text = "Test NOW.", TextSize = 28, Font = Enum.Font.SourceSansBold,
	Size = UDim2.new(0, 260, 0, 64), Position = UDim2.new(0.5, -130, 0.5, -32),
	BackgroundColor3 = Color3.fromRGB(0, 140, 70), TextColor3 = Color3.new(1, 1, 1) }, screen)
local panel = make("Frame", { Name = "Panel", Visible = false, Size = UDim2.new(0, 520, 0.7, 0),
	Position = UDim2.new(0.5, -260, 0.15, 0), BackgroundColor3 = Color3.fromRGB(25, 27, 32), BackgroundTransparency = 0.05 }, screen)
local title = make("TextLabel", { Size = UDim2.new(1, -90, 0, 30), Position = UDim2.new(0, 10, 0, 4), BackgroundTransparency = 1,
	Font = Enum.Font.SourceSansBold, TextSize = 20, TextColor3 = Color3.new(1, 1, 1), TextXAlignment = Enum.TextXAlignment.Left,
	Text = "Testing..." }, panel)
local status = make("TextLabel", { Size = UDim2.new(1, -20, 0, 40), Position = UDim2.new(0, 10, 0, 34), BackgroundTransparency = 1,
	Font = Enum.Font.SourceSans, TextSize = 16, TextWrapped = true, TextColor3 = Color3.fromRGB(255, 220, 120),
	TextXAlignment = Enum.TextXAlignment.Left, Text = "" }, panel)
local hide = make("TextButton", { Size = UDim2.new(0, 72, 0, 26), Position = UDim2.new(1, -80, 0, 6), Text = "Hide", TextSize = 16,
	BackgroundColor3 = Color3.fromRGB(70, 74, 85), TextColor3 = Color3.new(1, 1, 1) }, panel)
local show = make("TextButton", { Visible = false, Size = UDim2.new(0, 130, 0, 30), Position = UDim2.new(0, 10, 0.5, 0),
	Text = "Show results", TextSize = 16, BackgroundColor3 = Color3.fromRGB(70, 74, 85), TextColor3 = Color3.new(1, 1, 1) }, screen)
local list = make("ScrollingFrame", { Size = UDim2.new(1, -16, 1, -84), Position = UDim2.new(0, 8, 0, 78), BackgroundTransparency = 1,
	BorderSizePixel = 0, ScrollBarThickness = 8, CanvasSize = UDim2.new(0, 0, 0, 0) }, panel)
local layout = make("UIListLayout", { SortOrder = Enum.SortOrder.LayoutOrder, Padding = UDim.new(0, 2) }, list)

hide.MouseButton1Click:Connect(function() panel.Visible = false; show.Visible = true end)
show.MouseButton1Click:Connect(function() panel.Visible = true; show.Visible = false end)

local entries, seen, order = {}, {}, 0
local report = nil
local function addRow(name, ok, detail)
	local previous = seen[name]
	if previous then previous.row:Destroy(); table.remove(entries, table.find(entries, previous)) end
	order += 1
	local entry = { name = name, ok = ok, detail = detail or "" }
	local mark = ok == true and "[ OK ]  " or ok == false and "[FAIL]  " or "[ -- ]  "
	local colour = ok == true and Color3.fromRGB(110, 230, 120) or ok == false and Color3.fromRGB(255, 110, 100) or Color3.fromRGB(180, 180, 180)
	local text = mark .. name
	if ok ~= true and entry.detail ~= "" then text ..= "\n          " .. entry.detail end
	entry.row = make("TextLabel", { Size = UDim2.new(1, -12, 0, (ok ~= true and entry.detail ~= "") and 38 or 20),
		BackgroundTransparency = 1, Font = Enum.Font.Code, TextSize = 13, TextColor3 = colour, TextWrapped = true,
		TextXAlignment = Enum.TextXAlignment.Left, TextYAlignment = Enum.TextYAlignment.Top, Text = text,
		LayoutOrder = (ok == false and 0 or 100000) + order }, list)
	table.insert(entries, entry)
	seen[name] = entry
	local height = 0
	for _, e in ipairs(entries) do height += e.row.Size.Y.Offset + 2 end
	list.CanvasSize = UDim2.new(0, 0, 0, height + 10)
end
local function result(name, ok, detail)
	addRow(name, ok, detail)
	print(("[TEST client] %s %s %s"):format(ok and "PASS" or ok == false and "FAIL" or "SKIP", name, detail or ""))
	if report then pcall(report.FireServer, report, name, ok, detail or "") end
end

-- waits up to `seconds` for fn to return true
local function expect(name, fn, seconds)
	local left, last = seconds or 8, ""
	repeat
		local ok, value = pcall(fn)
		if ok and value == true then result(name, true); return true end
		last = tostring(value)
		left -= task.wait(0.25)
	until left <= 0
	result(name, false, last:sub(1, 120))
	return false
end
local function near(a, b) return math.abs(a - b) < 0.2 end

local function run()
	local started = os.clock()
	local link = ReplicatedStorage:WaitForChild("TestLink", 15)
	local echo = ReplicatedStorage:WaitForChild("TestEcho", 5)
	report = ReplicatedStorage:WaitForChild("TestReport", 5)
	if not (link and echo and report) then
		result("test remotes reached the player", false, "TestLink/TestEcho/TestReport missing")
		return
	end

	local serverDone, serverCount, pongs = false, 0, 0
	link.OnClientEvent:Connect(function(what, name, ok, detail)
		if what == "result" then serverCount += 1; addRow("Server: " .. tostring(name), ok == true, tostring(detail or ""))
		elseif what == "serverdone" then serverDone = true
		elseif what == "pong" then pongs += 1 end
	end)
	local echoed = {}
	echo.OnClientEvent:Connect(function(id, a, b) echoed[id] = { a, b } end)
	local ask = ReplicatedStorage:FindFirstChild("TestAsk")
	if ask then ask.OnClientInvoke = function(n) return n + 1 end end
	link:FireServer("start")

	title.Text = "1/4  What the server changes"
	status.Text = "Watching for the server's changes. Walk around if you like."
	task.wait(3)
	expect("workspace.Terrain exists", function() return workspace.Terrain ~= nil end, 2)
	expect("Picture and sound ids changed during play", function()
		return workspace.PaintMe.Picture.Texture:find("face") ~= nil and workspace.PaintMe.Noise.SoundId:find("uuhhh") ~= nil
	end)
	expect("ObjectValue made by a script", function() return game:GetService("ReplicatedStorage").Link.Value == workspace.PaintMe end)
	expect("BallSocketConstraint with both ends", function()
		local socket = workspace.PaintMe.Socket
		return socket.Attachment0 ~= nil and socket.Attachment0.Name == "SocketA" and socket.Attachment1 ~= nil
	end)
	expect("Server teleports your character", function()
		local root = game:GetService("Players").LocalPlayer.Character.HumanoidRootPart
		return (root.Position - Vector3.new(-20, 6, -20)).Magnitude < 12
	end)
	expect("Map part moved", function() return near(workspace.MoveMe.Position.Y, 14) end)
	expect("Map part recoloured", function() return near(workspace.PaintMe.Color.G, 1) and near(workspace.PaintMe.Transparency, 0.25) end)
	expect("Attribute set on a map part", function() return workspace.PaintMe:GetAttribute("Painted") == 3 end)
	expect("Map part destroyed", function() return workspace:FindFirstChild("RemoveMe") == nil end)
	expect("Server tween", function() return near(workspace.TweenMe.Position.Y, 24) end)
	expect("Sign from the place file", function() return workspace.Sign.SignGui.Words.Text ~= "" end, 4)
	expect("Sign text changed", function() return workspace.Sign.SignGui.Words.Text == "changed by the server" end)
	expect("New part", function() local p = workspace.MadePart return near(p.Size.Y, 6) and near(p.Position.Z, 20) and p.Material == Enum.Material.Neon end)
	expect("Attribute on a new part", function() return workspace.MadePart:GetAttribute("Kind") == "made" end)
	expect("Tag on a new part", function() return game:GetService("CollectionService"):HasTag(workspace.MadePart, "featuretest") end)
	expect("ProximityPrompt on a new part", function() return workspace.MadePart.MadePrompt.ActionText ~= "" end)
	expect("New BillboardGui", function() return workspace.MadePart.MadeBillboard.Words.Text == "billboard" end)
	expect("New model; value changed later", function() return workspace.MadeModel.Inner.Note.Value == "second" end)
	expect("Clone from ServerStorage", function() return workspace.Cloned.Body.Mesh.ClassName == "SpecialMesh" and workspace.Cloned.Body.Gui.Label.Text == "cloned" end)
	expect("New light", function() return near(workspace.LightMe.MadeLight.Range, 30) end)
	expect("New particles", function() return near(workspace.LightMe.MadeParticles.Lifetime.Max, 2) end)
	expect("New value in ReplicatedStorage", function() return ReplicatedStorage.MadeValue.Value == 42 end)
	expect("Lighting changed", function() return near(game:GetService("Lighting").ClockTime, 6.5) or game:GetService("Lighting").ClockTime end)
	expect("Unanchored part falls", function() return workspace.Faller.Position.Y < 15 or workspace.Faller.Position.Y end)
	expect("Team assigned", function() return player.Team ~= nil and player.Team.Name == "Testers" end)
	expect("leaderstats", function() return player.leaderstats.Coins.Value == 25 end)
	expect("Player attribute", function() return player:GetAttribute("Ready") == true end)
	expect("New ScreenGui in PlayerGui", function() return playerGui.ServerGui.Hello.Text == "hello " .. player.Name end)
	expect("Character exists", function() return player.Character.HumanoidRootPart ~= nil end)
	expect("Server set WalkSpeed", function() local h = player.Character.Humanoid return h.WalkSpeed == 24 or h.WalkSpeed end)
	expect("Server damaged you", function() local h = player.Character.Humanoid return h.Health < h.MaxHealth or h.Health end, 4)
	expect("Tool from StarterPack", function() return player.Backpack:FindFirstChild("TestTool") ~= nil or player.Character:FindFirstChild("TestTool") ~= nil end)
	expect("ProximityPrompt on a map part", function() return workspace.PromptMe.Prompt.ActionText == "Test" end, 4)
	expect("Highlight under a script", function() return script.Highlight.ClassName == "Highlight" end, 3)
	expect("SoundService sound", function() return game:GetService("SoundService").TestSound.ClassName == "Sound" end, 3)
	expect("RunContext=Client script in Workspace", function() return workspace:GetAttribute("RunContextClientRan") == true end, 5)
	expect("require a ModuleScript", function() return require(ReplicatedStorage.TestModule).answer == 42 end, 4)

	title.Text = "2/4  Remotes"
	status.Text = "Sending every kind of value to the server and back."
	local function roundTrip(name, value, kind, same)
		echoed[name] = nil
		local sent, problem = pcall(echo.FireServer, echo, name, value)
		if not sent then result("Remote: " .. name, false, tostring(problem):sub(1, 100)); return end
		expect("Remote: " .. name, function()
			local back = echoed[name]
			if not back then return "no answer" end
			if back[1] ~= kind then return "server saw " .. tostring(back[1]) end
			if typeof(back[2]) ~= kind then return "came back as " .. typeof(back[2]) end
			if same and not same(back[2]) then return "value changed: " .. tostring(back[2]) end
			return true
		end, 4)
	end
	roundTrip("number", 12.5, "number", function(v) return v == 12.5 end)
	roundTrip("string", "hi", "string", function(v) return v == "hi" end)
	roundTrip("boolean", true, "boolean", function(v) return v == true end)
	roundTrip("nested table", { a = { b = 3 } }, "table", function(v) return v.a.b == 3 end)
	roundTrip("array", { 4, 5, 6 }, "table", function(v) return v[3] == 6 end)
	roundTrip("Vector3", Vector3.new(1, 2, 3), "Vector3", function(v) return v.Z == 3 end)
	roundTrip("Vector2", Vector2.new(1, 2), "Vector2", function(v) return v.Y == 2 end)
	roundTrip("CFrame", CFrame.new(1, 2, 3), "CFrame", function(v) return v.Y == 2 end)
	roundTrip("Color3", Color3.new(1, 0, 0), "Color3", function(v) return v.R == 1 end)
	roundTrip("UDim2", UDim2.new(0.5, 10, 0, 20), "UDim2", function(v) return v.X.Offset == 10 end)
	roundTrip("EnumItem", Enum.Material.Neon, "EnumItem", function(v) return v == Enum.Material.Neon end)
	roundTrip("BrickColor", BrickColor.new("Bright red"), "BrickColor")
	roundTrip("NumberRange", NumberRange.new(1, 2), "NumberRange", function(v) return v.Max == 2 end)
	roundTrip("buffer", buffer.fromstring("abc"), "buffer", function(v) return buffer.tostring(v) == "abc" end)
	local function asks(name, id, ...)
		local arguments = table.pack(...)
		echoed[id] = nil
		pcall(echo.FireServer, echo, id, table.unpack(arguments, 1, arguments.n))
		expect(name, function() return echoed[id] ~= nil and echoed[id][1] == true end, 4)
	end
	asks("Remote: nil between values", "nil-middle", nil, 5)
	asks("Remote: refers to a map part", "instance-map", workspace:FindFirstChild("PaintMe"))
	asks("Remote: refers to a new part", "instance-server-made", workspace:FindFirstChild("MadePart"))

	local function invoke(name, test)
		local answer = nil
		task.spawn(function() answer = table.pack(pcall(test)) end)
		expect(name, function()
			if not answer then return "no answer" end
			return answer[1] == true and answer[2] == true or tostring(answer[2])
		end, 6)
	end
	invoke("RemoteFunction: numbers", function()
		local sum, word = ReplicatedStorage.TestFunction:InvokeServer(2, 3)
		return sum == 5 and word == "sum" or tostring(sum) .. " " .. tostring(word)
	end)
	invoke("RemoteFunction: table back", function()
		local t = ReplicatedStorage.TestFunction:InvokeServer("table", 7)
		return t.n == 7 and t.list[2] == 2
	end)
	link:FireServer("askme")

	do
		local late = ReplicatedStorage:WaitForChild("LateRemote", 6)
		if not late then result("RemoteEvent made after join", false, "never arrived")
		else
			local got = nil
			late.OnClientEvent:Connect(function(word, part) got = { word, part } end)
			late:FireServer("ping", 9)
			expect("RemoteEvent made after join", function() return got ~= nil and got[1] == "pong" end, 5)
			expect("New part passed from server to you", function() return got ~= nil and got[2] == workspace.MadePart end, 2)
		end
		local loose = ReplicatedStorage:WaitForChild("LateUnreliable", 3)
		if not loose then result("UnreliableRemoteEvent", false, "never arrived")
		else
			local count = 0
			loose.OnClientEvent:Connect(function() count += 1 end)
			for i = 1, 20 do loose:FireServer(i); task.wait(0.1) end
			expect("UnreliableRemoteEvent", function() return count >= 15 or count .. " of 20 came back" end, 3)
		end
	end

	title.Text = "3/4  Endurance (90 seconds)"
	do
		local mover = workspace:FindFirstChild("Mover")
		local first = mover and mover:GetAttribute("Count") or 0
		local updates, connection = 0, nil
		if mover then connection = mover:GetPropertyChangedSignal("Position"):Connect(function() updates += 1 end) end
		local sentBefore, pongsBefore = 0, pongs
		for second = 1, 90 do
			status.Text = ("Keeping the connection busy: %d s left. Stay in the game."):format(90 - second)
			if second % 2 == 0 then pcall(link.FireServer, link, "ping"); sentBefore += 1 end
			task.wait(1)
		end
		task.wait(1)
		if connection then connection:Disconnect() end
		local last = mover and mover:GetAttribute("Count") or 0
		result("Endurance: attribute keeps updating", last - first >= 140, "advanced " .. tostring(last - first) .. " of about 180")
		result("Endurance: moving part keeps updating", updates >= 120, updates .. " position changes")
		local back = pongs - pongsBefore
		result("Endurance: remote pings answered", back >= sentBefore - 3, back .. " of " .. sentBefore)
	end

	title.Text = "4/4  Your turn (60 seconds)"
	status.Text = "Behind spawn: click the block ClickMe, hold E at PromptMe and at the tall orange part, equip TestTool and click."
	panel.Size = UDim2.new(0, 520, 0.35, 0); panel.Position = UDim2.new(0.5, -260, 0, 50)
	local wanted = { "You: ClickDetector", "You: ProximityPrompt on a map part", "You: ProximityPrompt on a new part",
		"You: server sees the tool equipped", "You: server sees the tool used" }
	for left = 60, 1, -1 do
		local done = 0
		for _, name in ipairs(wanted) do if seen["Server: " .. name] then done += 1 end end
		if done == #wanted and serverDone then break end
		title.Text = ("4/4  Your turn: %d s, %d of %d done"):format(left, done, #wanted)
		task.wait(1)
	end
	for _, name in ipairs(wanted) do
		if not seen["Server: " .. name] then result(name, nil, "not seen (skipped, or it does not work)") end
	end
	if not serverDone then
		result("server finished its own checks", false, serverCount .. " server results arrived")
	end

	local passed, failed, skipped, failures = 0, 0, 0, {}
	for _, e in ipairs(entries) do
		if e.ok == true then passed += 1 elseif e.ok == false then failed += 1; table.insert(failures, e.name) else skipped += 1 end
	end
	panel.Size = UDim2.new(0, 520, 0.8, 0); panel.Position = UDim2.new(0.5, -260, 0.1, 0)
	panel.Visible = true; show.Visible = false
	list.CanvasPosition = Vector2.new(0, 0)
	title.Text = ("DONE: %d worked, %d failed, %d skipped"):format(passed, failed, skipped)
	status.Text = ("Failures are listed first. Took %d s. Rejoin to run it again."):format(os.clock() - started)
	local summary = ("SUMMARY %d passed, %d failed, %d skipped: %s"):format(passed, failed, skipped, table.concat(failures, "; "))
	if report then pcall(report.FireServer, report, summary, failed == 0, "") end
	print("[TEST client] " .. summary)
end

local running = false
button.MouseButton1Click:Connect(function()
	if running then return end
	running = true
	button.Visible = false
	panel.Visible = true
	local ok, problem = pcall(run)
	if not ok then
		result("the test script itself stopped", false, tostring(problem):sub(1, 150))
		title.Text = "Stopped early"
	end
end)
