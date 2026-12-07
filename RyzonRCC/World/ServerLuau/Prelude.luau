--!nocheck
-- RyzonRCC server-side Luau runtime: the Roblox scripting API on top of the host primitives in __n.
-- Instances are userdata proxies (identity-cached per id); datatypes, signals and the scheduler live here.
-- Values crossing into the host are tagged: z nil, b bool, n number, s string, i instance, v3, v2, cf, c3, bc,
-- u1, u2, e (EnumItem value), t (table: count, then key/value pairs).

local N = __n
local GLOBALS = _G
local rawtypeof = typeof
local type = type -- this file keeps seeing its datatypes as tables; scripts get GLOBALS.type below
local now = 0
local currentDt = 1 / 30

local function log(level, ...)
	local parts = table.pack(...)
	for i = 1, parts.n do parts[i] = tostring(parts[i]) end
	N.log(level, table.concat(parts, " ", 1, parts.n))
end

local function cap(k)
	return string.upper(string.sub(k, 1, 1)) .. string.sub(k, 2)
end

---------------------------------------------------------------------------------------------------------------
-- Datatypes
---------------------------------------------------------------------------------------------------------------

local V3 = { __type = "Vector3" }
local V2 = { __type = "Vector2" }
local CF = { __type = "CFrame" }
local C3 = { __type = "Color3" }
local BC = { __type = "BrickColor" }
local UD = { __type = "UDim" }
local UD2 = { __type = "UDim2" }
local RAY = { __type = "Ray" }
local EI = { __type = "EnumItem" }
local ET = { __type = "Enum" }
local ENUMS = { __type = "Enums" }

local function v3(x, y, z) return setmetatable({ X = x or 0, Y = y or 0, Z = z or 0 }, V3) end
local function isv3(v) return getmetatable(v) == V3 end

local V3m = {}
function V3m.Lerp(a, b, t) return v3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t) end
function V3m.Dot(a, b) return a.X * b.X + a.Y * b.Y + a.Z * b.Z end
function V3m.Cross(a, b) return v3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X) end
function V3m.FuzzyEq(a, b, eps) eps = eps or 1e-5; return math.abs(a.X - b.X) <= eps and math.abs(a.Y - b.Y) <= eps and math.abs(a.Z - b.Z) <= eps end
function V3m.Min(a, b) return v3(math.min(a.X, b.X), math.min(a.Y, b.Y), math.min(a.Z, b.Z)) end
function V3m.Max(a, b) return v3(math.max(a.X, b.X), math.max(a.Y, b.Y), math.max(a.Z, b.Z)) end
function V3m.Abs(a) return v3(math.abs(a.X), math.abs(a.Y), math.abs(a.Z)) end
function V3m.Floor(a) return v3(math.floor(a.X), math.floor(a.Y), math.floor(a.Z)) end
function V3m.Ceil(a) return v3(math.ceil(a.X), math.ceil(a.Y), math.ceil(a.Z)) end
function V3m.Angle(a, b)
	local d = V3m.Dot(a, b) / (math.max(1e-9, math.sqrt(V3m.Dot(a, a) * V3m.Dot(b, b))))
	return math.acos(math.clamp(d, -1, 1))
end
local function v3mag(a) return math.sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z) end
local function v3unit(a)
	local m = v3mag(a)
	if m == 0 then return v3(0 / 0, 0 / 0, 0 / 0) end
	return v3(a.X / m, a.Y / m, a.Z / m)
end
V3.__index = function(v, k)
	if k == "x" then return rawget(v, "X") elseif k == "y" then return rawget(v, "Y") elseif k == "z" then return rawget(v, "Z") end
	if k == "Magnitude" or k == "magnitude" then return v3mag(v) end
	if k == "Unit" or k == "unit" then return v3unit(v) end
	return V3m[k] or V3m[cap(k)]
end
V3.__add = function(a, b) return v3(a.X + b.X, a.Y + b.Y, a.Z + b.Z) end
V3.__sub = function(a, b) return v3(a.X - b.X, a.Y - b.Y, a.Z - b.Z) end
V3.__mul = function(a, b)
	if type(a) == "number" then return v3(b.X * a, b.Y * a, b.Z * a) end
	if type(b) == "number" then return v3(a.X * b, a.Y * b, a.Z * b) end
	return v3(a.X * b.X, a.Y * b.Y, a.Z * b.Z)
end
V3.__div = function(a, b)
	if type(b) == "number" then return v3(a.X / b, a.Y / b, a.Z / b) end
	if type(a) == "number" then return v3(a / b.X, a / b.Y, a / b.Z) end
	return v3(a.X / b.X, a.Y / b.Y, a.Z / b.Z)
end
V3.__idiv = function(a, b) local r = V3.__div(a, b); return v3(math.floor(r.X), math.floor(r.Y), math.floor(r.Z)) end
V3.__unm = function(a) return v3(-a.X, -a.Y, -a.Z) end
V3.__eq = function(a, b) return a.X == b.X and a.Y == b.Y and a.Z == b.Z end
V3.__tostring = function(a) return string.format("%g, %g, %g", a.X, a.Y, a.Z) end

local Vector3 = {}
function Vector3.new(x, y, z) return v3(tonumber(x) or 0, tonumber(y) or 0, tonumber(z) or 0) end
Vector3.zero = v3(0, 0, 0)
Vector3.one = v3(1, 1, 1)
Vector3.xAxis = v3(1, 0, 0)
Vector3.yAxis = v3(0, 1, 0)
Vector3.zAxis = v3(0, 0, 1)
local NORMALS = { [0] = v3(1, 0, 0), v3(0, 1, 0), v3(0, 0, 1), v3(-1, 0, 0), v3(0, -1, 0), v3(0, 0, -1) }
function Vector3.FromNormalId(n) if type(n) == "table" then n = n.Value end return NORMALS[n] or v3() end
function Vector3.FromAxis(a) if type(a) == "table" then a = a.Value end return ({ [0] = v3(1, 0, 0), v3(0, 1, 0), v3(0, 0, 1) })[a] or v3() end

local function v2(x, y) return setmetatable({ X = x or 0, Y = y or 0 }, V2) end
V2.__index = function(v, k)
	if k == "x" then return rawget(v, "X") elseif k == "y" then return rawget(v, "Y") end
	if k == "Magnitude" or k == "magnitude" then return math.sqrt(v.X * v.X + v.Y * v.Y) end
	if k == "Unit" or k == "unit" then local m = math.sqrt(v.X * v.X + v.Y * v.Y); return v2(v.X / m, v.Y / m) end
	if k == "Dot" then return function(a, b) return a.X * b.X + a.Y * b.Y end end
	if k == "Lerp" or k == "lerp" then return function(a, b, t) return v2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t) end end
	return nil
end
V2.__add = function(a, b) return v2(a.X + b.X, a.Y + b.Y) end
V2.__sub = function(a, b) return v2(a.X - b.X, a.Y - b.Y) end
V2.__mul = function(a, b)
	if type(a) == "number" then return v2(b.X * a, b.Y * a) end
	if type(b) == "number" then return v2(a.X * b, a.Y * b) end
	return v2(a.X * b.X, a.Y * b.Y)
end
V2.__div = function(a, b) if type(b) == "number" then return v2(a.X / b, a.Y / b) end return v2(a.X / b.X, a.Y / b.Y) end
V2.__unm = function(a) return v2(-a.X, -a.Y) end
V2.__eq = function(a, b) return a.X == b.X and a.Y == b.Y end
V2.__tostring = function(a) return string.format("%g, %g", a.X, a.Y) end
local Vector2 = { new = function(x, y) return v2(tonumber(x) or 0, tonumber(y) or 0) end }
Vector2.zero = v2(0, 0)
Vector2.one = v2(1, 1)

-- CFrame: array part holds x, y, z, r00, r01, r02, r10, r11, r12, r20, r21, r22
local function cf(x, y, z, a, b, c, d, e, f, g, h, i)
	return setmetatable({ x, y, z, a or 1, b or 0, c or 0, d or 0, e or 1, f or 0, g or 0, h or 0, i or 1 }, CF)
end
local function cfmul(A, B)
	local a1, a2, a3, a4, a5, a6, a7, a8, a9 = A[4], A[5], A[6], A[7], A[8], A[9], A[10], A[11], A[12]
	local b1, b2, b3, b4, b5, b6, b7, b8, b9 = B[4], B[5], B[6], B[7], B[8], B[9], B[10], B[11], B[12]
	return cf(
		A[1] + a1 * B[1] + a2 * B[2] + a3 * B[3],
		A[2] + a4 * B[1] + a5 * B[2] + a6 * B[3],
		A[3] + a7 * B[1] + a8 * B[2] + a9 * B[3],
		a1 * b1 + a2 * b4 + a3 * b7, a1 * b2 + a2 * b5 + a3 * b8, a1 * b3 + a2 * b6 + a3 * b9,
		a4 * b1 + a5 * b4 + a6 * b7, a4 * b2 + a5 * b5 + a6 * b8, a4 * b3 + a5 * b6 + a6 * b9,
		a7 * b1 + a8 * b4 + a9 * b7, a7 * b2 + a8 * b5 + a9 * b8, a7 * b3 + a8 * b6 + a9 * b9)
end
local function cfpoint(A, v)
	return v3(A[1] + A[4] * v.X + A[5] * v.Y + A[6] * v.Z, A[2] + A[7] * v.X + A[8] * v.Y + A[9] * v.Z,
		A[3] + A[10] * v.X + A[11] * v.Y + A[12] * v.Z)
end
local function cfvector(A, v)
	return v3(A[4] * v.X + A[5] * v.Y + A[6] * v.Z, A[7] * v.X + A[8] * v.Y + A[9] * v.Z, A[10] * v.X + A[11] * v.Y + A[12] * v.Z)
end
local function cfinv(A)
	local r1, r2, r3, r4, r5, r6, r7, r8, r9 = A[4], A[7], A[10], A[5], A[8], A[11], A[6], A[9], A[12]
	local x, y, z = A[1], A[2], A[3]
	return cf(-(r1 * x + r2 * y + r3 * z), -(r4 * x + r5 * y + r6 * z), -(r7 * x + r8 * y + r9 * z), r1, r2, r3, r4, r5, r6, r7, r8, r9)
end
local function cfquat(A)
	local m00, m01, m02, m10, m11, m12, m20, m21, m22 = A[4], A[5], A[6], A[7], A[8], A[9], A[10], A[11], A[12]
	local tr = m00 + m11 + m22
	local qw, qx, qy, qz
	if tr > 0 then
		local s = math.sqrt(tr + 1) * 2
		qw = 0.25 * s; qx = (m21 - m12) / s; qy = (m02 - m20) / s; qz = (m10 - m01) / s
	elseif m00 > m11 and m00 > m22 then
		local s = math.sqrt(1 + m00 - m11 - m22) * 2
		qw = (m21 - m12) / s; qx = 0.25 * s; qy = (m01 + m10) / s; qz = (m02 + m20) / s
	elseif m11 > m22 then
		local s = math.sqrt(1 + m11 - m00 - m22) * 2
		qw = (m02 - m20) / s; qx = (m01 + m10) / s; qy = 0.25 * s; qz = (m12 + m21) / s
	else
		local s = math.sqrt(1 + m22 - m00 - m11) * 2
		qw = (m10 - m01) / s; qx = (m02 + m20) / s; qy = (m12 + m21) / s; qz = 0.25 * s
	end
	return qx, qy, qz, qw
end
local function quatcf(x, y, z, qx, qy, qz, qw)
	local n = math.sqrt(qx * qx + qy * qy + qz * qz + qw * qw)
	if n == 0 then return cf(x, y, z) end
	qx, qy, qz, qw = qx / n, qy / n, qz / n, qw / n
	return cf(x, y, z,
		1 - 2 * (qy * qy + qz * qz), 2 * (qx * qy - qz * qw), 2 * (qx * qz + qy * qw),
		2 * (qx * qy + qz * qw), 1 - 2 * (qx * qx + qz * qz), 2 * (qy * qz - qx * qw),
		2 * (qx * qz - qy * qw), 2 * (qy * qz + qx * qw), 1 - 2 * (qx * qx + qy * qy))
end
local function cfangles(rx, ry, rz)
	local cx, sx, cy, sy, cz, sz = math.cos(rx), math.sin(rx), math.cos(ry), math.sin(ry), math.cos(rz), math.sin(rz)
	-- R = Rx * Ry * Rz
	return cf(0, 0, 0,
		cy * cz, -cy * sz, sy,
		cx * sz + sx * sy * cz, cx * cz - sx * sy * sz, -sx * cy,
		sx * sz - cx * sy * cz, sx * cz + cx * sy * sz, cx * cy)
end
local function cflook(eye, target, up)
	up = up or v3(0, 1, 0)
	local f = v3unit(target - eye)
	if f.X ~= f.X then return cf(eye.X, eye.Y, eye.Z) end
	local r = V3m.Cross(f, up)
	if v3mag(r) < 1e-6 then r = V3m.Cross(f, v3(0, 0, 1)) end
	r = v3unit(r)
	local u = V3m.Cross(r, f)
	return cf(eye.X, eye.Y, eye.Z, r.X, u.X, -f.X, r.Y, u.Y, -f.Y, r.Z, u.Z, -f.Z)
end

local CFm = {}
function CFm.Inverse(a) return cfinv(a) end
function CFm.ToWorldSpace(a, b) return cfmul(a, b) end
function CFm.ToObjectSpace(a, b) return cfmul(cfinv(a), b) end
function CFm.PointToWorldSpace(a, v) return cfpoint(a, v) end
function CFm.PointToObjectSpace(a, v) return cfpoint(cfinv(a), v) end
function CFm.VectorToWorldSpace(a, v) return cfvector(a, v) end
function CFm.VectorToObjectSpace(a, v) return cfvector(cfinv(a), v) end
function CFm.GetComponents(a) return table.unpack(a, 1, 12) end
CFm.Components = CFm.GetComponents
function CFm.ToEulerAnglesXYZ(a)
	local ry = math.asin(math.clamp(a[6], -1, 1))
	local rx = math.atan2(-a[9], a[12])
	local rz = math.atan2(-a[5], a[4])
	return rx, ry, rz
end
CFm.toEulerAnglesXYZ = CFm.ToEulerAnglesXYZ
function CFm.ToOrientation(a)
	local rx = math.asin(math.clamp(-a[9], -1, 1))
	local ry = math.atan2(a[6], a[12])
	local rz = math.atan2(a[7], a[8])
	return rx, ry, rz
end
CFm.ToEulerAnglesYXZ = CFm.ToOrientation
function CFm.ToAxisAngle(a)
	local qx, qy, qz, qw = cfquat(a)
	local ang = 2 * math.acos(math.clamp(qw, -1, 1))
	local s = math.sqrt(1 - qw * qw)
	if s < 1e-6 then return v3(1, 0, 0), 0 end
	return v3(qx / s, qy / s, qz / s), ang
end
function CFm.Lerp(a, b, t)
	local ax, ay, az, aw = cfquat(a)
	local bx, by, bz, bw = cfquat(b)
	local d = ax * bx + ay * by + az * bz + aw * bw
	if d < 0 then bx, by, bz, bw, d = -bx, -by, -bz, -bw, -d end
	local s0, s1
	if d > 0.9995 then
		s0, s1 = 1 - t, t
	else
		local th = math.acos(d)
		local sn = math.sin(th)
		s0, s1 = math.sin((1 - t) * th) / sn, math.sin(t * th) / sn
	end
	return quatcf(a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t, a[3] + (b[3] - a[3]) * t,
		ax * s0 + bx * s1, ay * s0 + by * s1, az * s0 + bz * s1, aw * s0 + bw * s1)
end
function CFm.Orthonormalize(a) local qx, qy, qz, qw = cfquat(a); return quatcf(a[1], a[2], a[3], qx, qy, qz, qw) end
function CFm.FuzzyEq(a, b, eps)
	eps = eps or 1e-5
	for i = 1, 12 do if math.abs(a[i] - b[i]) > eps then return false end end
	return true
end

CF.__index = function(c, k)
	if k == "p" or k == "Position" or k == "position" then return v3(c[1], c[2], c[3]) end
	if k == "X" or k == "x" then return c[1] elseif k == "Y" or k == "y" then return c[2] elseif k == "Z" or k == "z" then return c[3] end
	if k == "lookVector" or k == "LookVector" then return v3(-c[6], -c[9], -c[12]) end
	if k == "RightVector" or k == "rightVector" or k == "XVector" then return v3(c[4], c[7], c[10]) end
	if k == "UpVector" or k == "upVector" or k == "YVector" then return v3(c[5], c[8], c[11]) end
	if k == "ZVector" then return v3(c[6], c[9], c[12]) end
	if k == "Rotation" then return cf(0, 0, 0, table.unpack(c, 4, 12)) end
	return CFm[k] or CFm[cap(k)]
end
CF.__mul = function(a, b)
	if getmetatable(b) == CF then return cfmul(a, b) end
	return cfpoint(a, b)
end
CF.__add = function(a, v) local c = table.clone(a); c[1] += v.X; c[2] += v.Y; c[3] += v.Z; return setmetatable(c, CF) end
CF.__sub = function(a, v) local c = table.clone(a); c[1] -= v.X; c[2] -= v.Y; c[3] -= v.Z; return setmetatable(c, CF) end
CF.__eq = function(a, b) for i = 1, 12 do if a[i] ~= b[i] then return false end end return true end
CF.__tostring = function(a)
	local t = {}
	for i = 1, 12 do t[i] = string.format("%g", a[i]) end
	return table.concat(t, ", ")
end

local CFrame = {}
function CFrame.new(...)
	local n = select("#", ...)
	local a, b, c = ...
	if n == 0 then return cf(0, 0, 0) end
	if n == 1 then return cf(a.X, a.Y, a.Z) end
	if n == 2 then return cflook(a, b) end
	if n == 3 then return cf(a, b, c) end
	if n == 7 then local x, y, z, qx, qy, qz, qw = ...; return quatcf(x, y, z, qx, qy, qz, qw) end
	return cf(...)
end
CFrame.identity = cf(0, 0, 0)
function CFrame.Angles(rx, ry, rz) return cfangles(rx or 0, ry or 0, rz or 0) end
CFrame.fromEulerAnglesXYZ = CFrame.Angles
function CFrame.fromEulerAnglesYXZ(rx, ry, rz)
	-- R = Ry * Rx * Rz
	return cfmul(cfmul(cfangles(0, ry, 0), cfangles(rx, 0, 0)), cfangles(0, 0, rz))
end
CFrame.fromOrientation = CFrame.fromEulerAnglesYXZ
CFrame.fromEulerAngles = CFrame.Angles
function CFrame.fromAxisAngle(axis, ang)
	local u = v3unit(axis)
	local s = math.sin(ang / 2)
	return quatcf(0, 0, 0, u.X * s, u.Y * s, u.Z * s, math.cos(ang / 2))
end
function CFrame.lookAt(at, target, up) return cflook(at, target, up) end
function CFrame.fromMatrix(p, vx, vy, vz)
	vz = vz or V3m.Cross(vx, vy)
	return cf(p.X, p.Y, p.Z, vx.X, vy.X, vz.X, vx.Y, vy.Y, vz.Y, vx.Z, vy.Z, vz.Z)
end

local function c3(r, g, b) return setmetatable({ R = r or 0, G = g or 0, B = b or 0 }, C3) end
C3.__index = function(c, k)
	if k == "r" then return rawget(c, "R") elseif k == "g" then return rawget(c, "G") elseif k == "b" then return rawget(c, "B") end
	if k == "Lerp" or k == "lerp" then return function(a, b, t) return c3(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t) end end
	if k == "ToHSV" then
		return function(c)
			local mx, mn = math.max(c.R, c.G, c.B), math.min(c.R, c.G, c.B)
			local d = mx - mn
			local h = 0
			if d > 0 then
				if mx == c.R then h = ((c.G - c.B) / d) % 6 elseif mx == c.G then h = (c.B - c.R) / d + 2 else h = (c.R - c.G) / d + 4 end
				h /= 6
			end
			return h, mx == 0 and 0 or d / mx, mx
		end
	end
	if k == "ToHex" then return function(c) return string.format("%02x%02x%02x", c.R * 255, c.G * 255, c.B * 255) end end
	return nil
end
C3.__eq = function(a, b) return a.R == b.R and a.G == b.G and a.B == b.B end
C3.__tostring = function(c) return string.format("%g, %g, %g", c.R, c.G, c.B) end
local Color3 = {}
function Color3.new(r, g, b) return c3(tonumber(r) or 0, tonumber(g) or 0, tonumber(b) or 0) end
function Color3.fromRGB(r, g, b) return c3((r or 0) / 255, (g or 0) / 255, (b or 0) / 255) end
function Color3.fromHSV(h, s, v)
	local i = math.floor(h * 6)
	local f = h * 6 - i
	local p, q, t = v * (1 - s), v * (1 - f * s), v * (1 - (1 - f) * s)
	i %= 6
	if i == 0 then return c3(v, t, p) elseif i == 1 then return c3(q, v, p) elseif i == 2 then return c3(p, v, t)
	elseif i == 3 then return c3(p, q, v) elseif i == 4 then return c3(t, p, v) end
	return c3(v, p, q)
end
function Color3.toHSV(c) return C3.__index(c, "ToHSV")(c) end
function Color3.fromHex(hex)
	hex = string.gsub(hex, "#", "")
	return c3(tonumber(string.sub(hex, 1, 2), 16) / 255, tonumber(string.sub(hex, 3, 4), 16) / 255, tonumber(string.sub(hex, 5, 6), 16) / 255)
end

local bcCache = {}
local function bcFromInfo(n, name, r, g, b)
	local e = bcCache[n]
	if e then return e end
	e = setmetatable({ Number = n, Name = name, Color = c3(r, g, b), r = r, g = g, b = b }, BC)
	bcCache[n] = e
	return e
end
BC.__index = function(_, k) if k == "number" then return nil end return nil end
BC.__eq = function(a, b) return a.Number == b.Number end
BC.__tostring = function(b) return b.Name end
local BrickColor = {}
function BrickColor.new(a, g, b)
	if getmetatable(a) == C3 then return bcFromInfo(N.bc("c", a.R, a.G, a.B)) end
	if type(a) == "string" then return bcFromInfo(N.bc("s", a)) end
	if g ~= nil then return bcFromInfo(N.bc("c", a, g, b)) end
	return bcFromInfo(N.bc("n", tonumber(a) or 194))
end
function BrickColor.random() return bcFromInfo(N.bc("r")) end
BrickColor.Random = BrickColor.random
function BrickColor.palette(i) return bcFromInfo(N.bc("p", i)) end
for name, num in { White = 1, Gray = 194, DarkGray = 199, Black = 26, Red = 21, Yellow = 24, Green = 28, Blue = 23 } do
	BrickColor[name] = function() return bcFromInfo(N.bc("n", num)) end
end
local function bcNumber(n) return bcFromInfo(N.bc("n", n)) end

local function udim(s, o) return setmetatable({ Scale = s or 0, Offset = o or 0 }, UD) end
UD.__add = function(a, b) return udim(a.Scale + b.Scale, a.Offset + b.Offset) end
UD.__sub = function(a, b) return udim(a.Scale - b.Scale, a.Offset - b.Offset) end
UD.__eq = function(a, b) return a.Scale == b.Scale and a.Offset == b.Offset end
UD.__tostring = function(a) return a.Scale .. ", " .. a.Offset end
local UDim = { new = function(s, o) return udim(tonumber(s) or 0, tonumber(o) or 0) end }
local function udim2(xs, xo, ys, yo) return setmetatable({ X = udim(xs, xo), Y = udim(ys, yo) }, UD2) end
UD2.__index = function(u, k)
	if k == "Width" then return u.X elseif k == "Height" then return u.Y end
	if k == "Lerp" then
		return function(a, b, t)
			return udim2(a.X.Scale + (b.X.Scale - a.X.Scale) * t, a.X.Offset + (b.X.Offset - a.X.Offset) * t,
				a.Y.Scale + (b.Y.Scale - a.Y.Scale) * t, a.Y.Offset + (b.Y.Offset - a.Y.Offset) * t)
		end
	end
	return nil
end
UD2.__add = function(a, b) return udim2(a.X.Scale + b.X.Scale, a.X.Offset + b.X.Offset, a.Y.Scale + b.Y.Scale, a.Y.Offset + b.Y.Offset) end
UD2.__sub = function(a, b) return udim2(a.X.Scale - b.X.Scale, a.X.Offset - b.X.Offset, a.Y.Scale - b.Y.Scale, a.Y.Offset - b.Y.Offset) end
UD2.__eq = function(a, b) return a.X == b.X and a.Y == b.Y end
UD2.__tostring = function(a) return "{" .. tostring(a.X) .. "}, {" .. tostring(a.Y) .. "}" end
local UDim2 = {}
function UDim2.new(xs, xo, ys, yo)
	if getmetatable(xs) == UD then return udim2(xs.Scale, xs.Offset, xo.Scale, xo.Offset) end
	return udim2(tonumber(xs) or 0, tonumber(xo) or 0, tonumber(ys) or 0, tonumber(yo) or 0)
end
function UDim2.fromScale(x, y) return udim2(x, 0, y, 0) end
function UDim2.fromOffset(x, y) return udim2(0, x, 0, y) end

local function ray(o, d) return setmetatable({ Origin = o, Direction = d }, RAY) end
RAY.__index = function(r, k)
	if k == "Unit" or k == "unit" then return ray(r.Origin, v3unit(r.Direction)) end
	if k == "ClosestPoint" then
		return function(self, p)
			local u = v3unit(self.Direction)
			local t = math.max(0, V3m.Dot(p - self.Origin, u))
			return self.Origin + u * t
		end
	end
	if k == "Distance" then return function(self, p) return v3mag(p - RAY.__index(self, "ClosestPoint")(self, p)) end end
	return nil
end
local Ray = { new = function(o, d) return ray(o or v3(), d or v3()) end }

-- Random: a small seeded generator with Roblox's methods (not Roblox's exact sequence)
do
	local R = {}
	R.__index = R
	R.__type = "Random"
	local function step(self)
		self.s = (self.s * 16807) % 2147483647
		return (self.s - 1) / 2147483646
	end
	local function new(seed)
		seed = seed or (os.clock() * 1000003 + math.random(1, 2147483000))
		local s = math.floor(math.abs(seed)) % 2147483646 + 1
		local r = setmetatable({ s = s }, R)
		step(r)
		return r
	end
	function R:NextNumber(a, b)
		if a == nil then return step(self) end
		return a + step(self) * (b - a)
	end
	function R:NextInteger(a, b) return math.min(b, math.floor(a + step(self) * (b - a + 1))) end
	function R:NextUnitVector()
		local z, t = step(self) * 2 - 1, step(self) * 2 * math.pi
		local k = math.sqrt(1 - z * z)
		return v3(k * math.cos(t), k * math.sin(t), z)
	end
	function R:Shuffle(t) for i = #t, 2, -1 do local j = self:NextInteger(1, i); t[i], t[j] = t[j], t[i] end end
	function R:Clone() return setmetatable({ s = self.s }, R) end
	GLOBALS.Random = { new = new }
end

-- Enums: the common values; unknown items resolve to a stable EnumItem with Value 0.
local ENUM_VALUES = {
	Material = { Plastic = 256, SmoothPlastic = 272, Neon = 288, Wood = 512, WoodPlanks = 528, Marble = 784, Slate = 800,
		Concrete = 816, Granite = 832, Brick = 848, Pebble = 864, Cobblestone = 880, CorrodedMetal = 1040, DiamondPlate = 1056,
		Foil = 1072, Metal = 1088, Grass = 1280, Sand = 1296, Fabric = 1312, Ice = 1536, Glass = 1568, ForceField = 1584 },
	PartType = { Ball = 0, Block = 1, Cylinder = 2 },
	SurfaceType = { Smooth = 0, Glue = 1, Weld = 2, Studs = 3, Inlet = 4, Universal = 5, Hinge = 6, Motor = 7, SteppingMotor = 8, SmoothNoOutlines = 10 },
	FormFactor = { Symmetric = 0, Brick = 1, Plate = 2, Custom = 3 },
	NormalId = { Right = 0, Top = 1, Back = 2, Left = 3, Bottom = 4, Front = 5 },
	HumanoidStateType = { FallingDown = 0, Ragdoll = 1, GettingUp = 2, Jumping = 3, Swimming = 4, Freefall = 5, Flying = 6,
		Landed = 7, Running = 8, RunningNoPhysics = 10, StrafingNoPhysics = 11, Climbing = 12, Seated = 13, PlatformStanding = 14,
		Dead = 15, Physics = 16, None = 18 },
	HumanoidRigType = { R6 = 0, R15 = 1 },
	ExplosionType = { NoCraters = 0, Craters = 1 },
	MeshType = { Head = 0, Torso = 1, Wedge = 2, Sphere = 3, Cylinder = 4, FileMesh = 5, Brick = 6, Prism = 7, Pyramid = 8, ParallelRamp = 9, RightAngleRamp = 10, CornerWedge = 11 },
	EasingStyle = { Linear = 0, Sine = 1, Back = 2, Quad = 3, Quart = 4, Quint = 5, Bounce = 6, Elastic = 7, Exponential = 8, Circular = 9, Cubic = 10 },
	EasingDirection = { In = 0, Out = 1, InOut = 2 },
	RaycastFilterType = { Blacklist = 0, Whitelist = 1, Exclude = 0, Include = 1 },
	KeyCode = {},
	UserInputType = {},
	CameraType = { Fixed = 0, Attach = 1, Watch = 2, Track = 3, Follow = 4, Custom = 5, Scriptable = 6, Orbital = 7 },
}
local enumTypes = {}
local function enumType(name)
	local t = enumTypes[name]
	if t then return t end
	local items = {}
	local values = ENUM_VALUES[name] or {}
	t = setmetatable({ _name = name, _items = items }, ET)
	for itemName, value in values do
		items[itemName] = setmetatable({ Name = itemName, Value = value, EnumType = t }, EI)
	end
	enumTypes[name] = t
	return t
end
ET.__index = function(t, k)
	if k == "GetEnumItems" then
		return function(self)
			local out = {}
			for _, it in rawget(self, "_items") do table.insert(out, it) end
			table.sort(out, function(a, b) return a.Value < b.Value end)
			return out
		end
	end
	local items = rawget(t, "_items")
	local it = items[k]
	if not it then
		it = setmetatable({ Name = k, Value = 0, EnumType = t }, EI)
		items[k] = it
	end
	return it
end
ET.__tostring = function(t) return rawget(t, "_name") end
EI.__tostring = function(e) return "Enum." .. rawget(e.EnumType, "_name") .. "." .. e.Name end
EI.__index = function(e, k) if k == "IsA" then return function(self, n) return rawget(self.EnumType, "_name") == n end end return nil end
local Enum = setmetatable({}, ENUMS)
ENUMS.__index = function(_, k) return enumType(k) end

local NR = {}
NR.__index = NR
local function numberRange(a, b) return setmetatable({ Min = a, Max = b or a }, NR) end
local function toHex(b) local s = buffer.tostring(b); return (string.gsub(s, ".", function(c) return string.format("%02X", string.byte(c)) end)) end
local function fromHex(h) return buffer.fromstring((string.gsub(h, "%x%x", function(p) return string.char(tonumber(p, 16)) end))) end
local TYPES = { [NR] = "NumberRange", [V3] = "Vector3", [V2] = "Vector2", [CF] = "CFrame", [C3] = "Color3", [BC] = "BrickColor", [UD] = "UDim",
	[UD2] = "UDim2", [RAY] = "Ray", [EI] = "EnumItem", [ET] = "Enum", [ENUMS] = "Enums" }
TYPES[getmetatable(GLOBALS.Random.new(0))] = "Random"

---------------------------------------------------------------------------------------------------------------
-- Instances
---------------------------------------------------------------------------------------------------------------

local InstMT = { __type = "Instance", __metatable = "The metatable is locked" }
__setinstmt(InstMT)
local proxies = {}
local classOf = {}
local idOf = __proxyid

local function wrap(id)
	if id == nil then return nil end
	local p = proxies[id]
	if p then return p end
	p = __mkproxy(id)
	proxies[id] = p
	return p
end

local function isInstance(v) return rawtypeof(v) == "Instance" end

function GLOBALS.typeof(v)
	if type(v) == "table" then
		local t = TYPES[getmetatable(v)]
		if t then return t end
	end
	return rawtypeof(v)
end
local typeof = GLOBALS.typeof

-- On Roblox the datatypes are not tables. Answering "table" sends a script's deep copy into an EnumItem, which
-- refers back to itself through its Enum, until the stack overflows.
function GLOBALS.type(v)
	local t = type(v)
	if t == "table" then
		local name = TYPES[getmetatable(v)]
		if name then return name == "Vector3" and "vector" or "userdata" end
	end
	return t
end

-- tagged encoding into an args array (out.n = count)
local function enc(out, v)
	local n = out.n
	local tv = type(v)
	if v == nil then out[n + 1] = "z"; out.n = n + 1
	elseif tv == "boolean" then out[n + 1] = "b"; out[n + 2] = v; out.n = n + 2
	elseif tv == "number" then out[n + 1] = "n"; out[n + 2] = v; out.n = n + 2
	elseif tv == "string" then out[n + 1] = "s"; out[n + 2] = v; out.n = n + 2
	elseif tv == "buffer" then out[n + 1] = "bf"; out[n + 2] = toHex(v); out.n = n + 2
	elseif tv == "userdata" then
		local id = idOf(v)
		if id then out[n + 1] = "i"; out[n + 2] = id; out.n = n + 2 else out[n + 1] = "z"; out.n = n + 1 end
	elseif tv == "table" then
		local mt = getmetatable(v)
		if mt == V3 then out[n + 1] = "v3"; out[n + 2] = v.X; out[n + 3] = v.Y; out[n + 4] = v.Z; out.n = n + 4
		elseif mt == CF then
			out[n + 1] = "cf"
			for i = 1, 12 do out[n + 1 + i] = v[i] end
			out.n = n + 13
		elseif mt == C3 then out[n + 1] = "c3"; out[n + 2] = v.R; out[n + 3] = v.G; out[n + 4] = v.B; out.n = n + 4
		elseif mt == BC then out[n + 1] = "bc"; out[n + 2] = v.Number; out.n = n + 2
		elseif mt == NR then out[n + 1] = "nr"; out[n + 2] = v.Min; out[n + 3] = v.Max; out.n = n + 3
		elseif mt == V2 then out[n + 1] = "v2"; out[n + 2] = v.X; out[n + 3] = v.Y; out.n = n + 3
		elseif mt == UD2 then out[n + 1] = "u2"; out[n + 2] = v.X.Scale; out[n + 3] = v.X.Offset; out[n + 4] = v.Y.Scale; out[n + 5] = v.Y.Offset; out.n = n + 5
		elseif mt == UD then out[n + 1] = "u1"; out[n + 2] = v.Scale; out[n + 3] = v.Offset; out.n = n + 3
		elseif mt == EI then out[n + 1] = "e"; out[n + 2] = v.Value; out[n + 3] = rawget(v.EnumType, "_name"); out.n = n + 3
		elseif mt == nil then
			local count = 0
			for _ in v do count += 1 end
			out[n + 1] = "t"; out[n + 2] = count; out.n = n + 2
			for k, val in v do enc(out, k); enc(out, val) end
		else out[n + 1] = "z"; out.n = n + 1 end
	else
		out[n + 1] = "z"; out.n = n + 1
	end
end

local function dec(a, i)
	local tag = a[i]
	if tag == "z" or tag == nil then return nil, i + 1
	elseif tag == "b" or tag == "n" or tag == "s" then return a[i + 1], i + 2
	elseif tag == "i" then return wrap(a[i + 1]), i + 2
	elseif tag == "v3" then return v3(a[i + 1], a[i + 2], a[i + 3]), i + 4
	elseif tag == "cf" then return cf(table.unpack(a, i + 1, i + 12)), i + 13
	elseif tag == "c3" then return c3(a[i + 1], a[i + 2], a[i + 3]), i + 4
	elseif tag == "bc" then return bcNumber(a[i + 1]), i + 2
	elseif tag == "v2" then return v2(a[i + 1], a[i + 2]), i + 3
	elseif tag == "nr" then return numberRange(a[i + 1], a[i + 2]), i + 3
	elseif tag == "bf" then return fromHex(a[i + 1]), i + 2
	elseif tag == "u2" then return udim2(a[i + 1], a[i + 2], a[i + 3], a[i + 4]), i + 5
	elseif tag == "u1" then return udim(a[i + 1], a[i + 2]), i + 3
	elseif tag == "e" then
		-- the host's own enum values stay numbers; one that names its enum is the EnumItem
		local value, name = a[i + 1], a[i + 2]
		if name == "" or name == nil then return value, i + 3 end
		local kind = Enum[name]
		for _, item in kind:GetEnumItems() do
			if item.Value == value then return item, i + 3 end
		end
		local item = kind[tostring(value)]
		item.Value = value
		return item, i + 3
	elseif tag == "t" then
		local count = a[i + 1]
		local t = {}
		local j = i + 2
		for _ = 1, count do
			local k, v
			k, j = dec(a, j)
			v, j = dec(a, j)
			if k ~= nil then t[k] = v end
		end
		return t, j
	end
	return nil, i + 1
end

local function decAll(a, i)
	local out, n = {}, 0
	while i <= a.n do
		local v
		v, i = dec(a, i)
		n += 1
		out[n] = v
	end
	return table.unpack(out, 1, n)
end

local function encArgs(prefix, ...)
	local out = prefix
	local args = table.pack(...)
	for k = 1, args.n do enc(out, args[k]) end
	return out
end

---------------------------------------------------------------------------------------------------------------
-- Scheduler
---------------------------------------------------------------------------------------------------------------

local threadScript = setmetatable({}, { __mode = "k" })
local closeFns = {}   -- game:BindToClose callbacks, run when the server is asked to stop
local deadScripts = {}
local scriptConns = {}
local sleepers = {}
local deferred = {}

local function scriptLabel(sid)
	if not sid then return "?" end
	local ok, name = pcall(N.fullname, sid)
	return ok and name or tostring(sid)
end

local function resume(co, ...)
	if coroutine.status(co) ~= "suspended" then return end
	local sid = threadScript[co]
	if sid and deadScripts[sid] then return end
	local ok, err = coroutine.resume(co, ...)
	if not ok then
		N.log(2, scriptLabel(sid) .. ": " .. tostring(err) .. "\n" .. debug.traceback(co))
	end
end

local function spawnThread(fn, sid, ...)
	local co = coroutine.create(fn)
	threadScript[co] = sid
	resume(co, ...)
	return co
end

local function currentScript()
	return threadScript[coroutine.running()]
end

local function sleep(t)
	t = tonumber(t) or 0
	if t < 1 / 60 then t = 1 / 60 end
	local co = coroutine.running()
	local t0 = now
	table.insert(sleepers, { co = co, at = now + t })
	coroutine.yield()
	return now - t0, now
end

local function delayCall(t, fn, ...)
	local sid = currentScript()
	local args = table.pack(...)
	local co = coroutine.create(function()
		sleep(t)
		fn(table.unpack(args, 1, args.n))
	end)
	threadScript[co] = sid
	resume(co)
	return co
end

GLOBALS.wait = function(t) return sleep(t) end
GLOBALS.Wait = GLOBALS.wait
GLOBALS.delay = function(t, fn) delayCall(t, fn) end
GLOBALS.Delay = GLOBALS.delay
GLOBALS.spawn = function(fn) local sid = currentScript(); table.insert(deferred, { fn = fn, sid = sid }) end
GLOBALS.Spawn = GLOBALS.spawn
GLOBALS.tick = function() return N.epoch() end
GLOBALS.time = function() return now end
GLOBALS.elapsedTime = function() return now end
GLOBALS.ElapsedTime = GLOBALS.elapsedTime
GLOBALS.print = function(...) log(0, ...) end
GLOBALS.warn = function(...) log(1, ...) end
GLOBALS.printidentity = function() log(0, "Current identity is 2") end
GLOBALS.version = function() return "0.712.0.7120919" end
GLOBALS.settings = function() return setmetatable({}, { __index = function() return setmetatable({}, { __index = function() return nil end }) end }) end
GLOBALS.UserSettings = GLOBALS.settings
GLOBALS.stats = function() return nil end

local task = {}
function task.wait(t) return sleep(t or 0) end
function task.spawn(fn, ...)
	if type(fn) == "thread" then resume(fn, ...) return fn end
	return spawnThread(fn, currentScript(), ...)
end
function task.defer(fn, ...)
	local args = table.pack(...)
	local co = type(fn) == "thread" and fn or coroutine.create(fn)
	if type(fn) ~= "thread" then threadScript[co] = currentScript() end
	table.insert(deferred, { co = co, args = args })
	return co
end
function task.delay(t, fn, ...) return delayCall(t, fn, ...) end
function task.cancel(co)
	for i = #sleepers, 1, -1 do if sleepers[i].co == co then table.remove(sleepers, i) end end
	pcall(coroutine.close, co)
end
function task.synchronize() end
function task.desynchronize() end
GLOBALS.task = task

---------------------------------------------------------------------------------------------------------------
-- Signals
---------------------------------------------------------------------------------------------------------------

local Signal = {}
Signal.__index = Signal
Signal.__type = "RBXScriptSignal"
local Connection = {}
Connection.__index = Connection
Connection.__type = "RBXScriptConnection"

local function newSignal(onConnect)
	return setmetatable({ _c = {}, _w = {}, _onconnect = onConnect }, Signal)
end

function Signal:Connect(fn)
	if type(fn) ~= "function" then error("Attempt to connect failed: Passed value is not a function", 2) end
	local sid = currentScript()
	local c = setmetatable({ _s = self, _fn = fn, _sid = sid, Connected = true }, Connection)
	table.insert(self._c, c)
	if sid then
		local list = scriptConns[sid]
		if not list then list = {}; scriptConns[sid] = list end
		table.insert(list, c)
	end
	if self._onconnect then
		local f = self._onconnect
		self._onconnect = nil
		f()
	end
	return c
end
Signal.connect = Signal.Connect
Signal.ConnectParallel = Signal.Connect
function Signal:Once(fn)
	local c
	c = self:Connect(function(...)
		c:Disconnect()
		fn(...)
	end)
	return c
end
function Signal:Wait()
	if self._onconnect then
		local f = self._onconnect
		self._onconnect = nil
		f()
	end
	table.insert(self._w, coroutine.running())
	return coroutine.yield()
end
Signal.wait = Signal.Wait
function Signal:Fire(...)
	if #self._w > 0 then
		local w = self._w
		self._w = {}
		for _, co in w do resume(co, ...) end
	end
	if #self._c > 0 then
		for _, c in table.clone(self._c) do
			if c.Connected then spawnThread(c._fn, c._sid, ...) end
		end
	end
end
function Connection:Disconnect()
	if not self.Connected then return end
	self.Connected = false
	local list = self._s._c
	for i = #list, 1, -1 do if list[i] == self then table.remove(list, i) break end end
end
Connection.disconnect = Connection.Disconnect

TYPES[Signal] = "RBXScriptSignal"
TYPES[Connection] = "RBXScriptConnection"

local EVENTS = {}
for _, e in { "Touched", "TouchEnded", "Changed", "ChildAdded", "ChildRemoved", "DescendantAdded", "DescendantRemoving",
	"AncestryChanged", "Destroying", "Activated", "Deactivated", "Equipped", "Unequipped", "Died", "HealthChanged", "Running",
	"Jumping", "StateChanged", "FreeFalling", "Climbing", "GettingUp", "Seated", "MoveToFinished", "PlayerAdded",
	"PlayerRemoving", "CharacterAdded", "CharacterRemoving", "CharacterAppearanceLoaded", "Chatted", "OnServerEvent",
	"Event", "MouseClick", "RightMouseClick", "MouseHoverEnter", "MouseHoverLeave", "Stepped", "Heartbeat", "RenderStepped",
	"PreSimulation", "PostSimulation", "PreAnimation", "PreRender", "Hit", "Ended", "Played", "Paused", "Resumed", "Stopped",
	"Triggered", "TriggerEnded", "PromptShown", "PromptHidden", "Selected", "Deselected", "Idled", "Close",
	"DidLoop", "Completed", "KeyframeReached", "PlayerChatted", "PlayerMembershipChanged", "PromptGamePassPurchaseFinished",
	"PromptProductPurchaseFinished", "PromptPurchaseFinished", "PromptTriggered", "PromptTriggerEnded",
	"PromptButtonHoldBegan", "PromptButtonHoldEnded" } do
	EVENTS[e] = true
end

local signals = {}
local function instSignal(id, name)
	local s = signals[id]
	if not s then s = {}; signals[id] = s end
	local sig = s[name]
	if not sig then
		sig = newSignal(function() N.listen(id, name) end)
		s[name] = sig
	end
	return sig
end

---------------------------------------------------------------------------------------------------------------
-- Instance methods
---------------------------------------------------------------------------------------------------------------

local callbacks = {}
local attributes = {}
local copyState, copyTags, answerInvoke
local function sendState(id, kind, name, value) -- to the players who have the instance
	local out = { id, kind, name, n = 3 }
	enc(out, value)
	N.state(table.unpack(out, 1, out.n))
end
local M = {}

local function check(self, method)
	local id = idOf(self)
	if not id then error("Expected ':' not '.' calling member function " .. method, 3) end
	return id
end

local function list(ids)
	local out = {}
	for i, id in ids do out[i] = wrap(id) end
	return out
end

function M.FindFirstChild(self, name, recursive)
	return wrap(N.find(check(self, "FindFirstChild"), tostring(name), recursive == true))
end
function M.FindFirstChildOfClass(self, cls)
	for _, id in N.children(check(self, "FindFirstChildOfClass")) do
		if N.cls(id) == cls then return wrap(id) end
	end
	return nil
end
function M.FindFirstChildWhichIsA(self, cls, recursive)
	local function scan(pid)
		for _, id in N.children(pid) do
			if N.isa(id, cls) then return id end
			if recursive then local r = scan(id); if r then return r end end
		end
		return nil
	end
	return wrap(scan(check(self, "FindFirstChildWhichIsA")))
end
function M.FindFirstAncestor(self, name)
	local p = N.parent(check(self, "FindFirstAncestor"))
	while p do
		if N.name(p) == name then return wrap(p) end
		p = N.parent(p)
	end
	return nil
end
function M.FindFirstAncestorOfClass(self, cls)
	local p = N.parent(check(self, "FindFirstAncestorOfClass"))
	while p do
		if N.cls(p) == cls then return wrap(p) end
		p = N.parent(p)
	end
	return nil
end
function M.FindFirstAncestorWhichIsA(self, cls)
	local p = N.parent(check(self, "FindFirstAncestorWhichIsA"))
	while p do
		if N.isa(p, cls) then return wrap(p) end
		p = N.parent(p)
	end
	return nil
end
function M.GetChildren(self) return list(N.children(check(self, "GetChildren"))) end
M.children = M.GetChildren
function M.GetDescendants(self)
	local out = {}
	local function scan(pid)
		for _, id in N.children(pid) do
			table.insert(out, wrap(id))
			scan(id)
		end
	end
	scan(check(self, "GetDescendants"))
	return out
end
function M.WaitForChild(self, name, timeout)
	local id = check(self, "WaitForChild")
	local c = N.find(id, tostring(name), false)
	if c then return wrap(c) end
	local t0 = now
	local warned = false
	while true do
		sleep(0)
		c = N.find(id, tostring(name), false)
		if c then return wrap(c) end
		if timeout and now - t0 >= timeout then return nil end
		if not timeout and not warned and now - t0 > 5 then
			warned = true
			log(1, "Infinite yield possible on '" .. N.fullname(id) .. ":WaitForChild(\"" .. tostring(name) .. "\")'")
		end
	end
end
function M.IsA(self, cls) return N.isa(check(self, "IsA"), cls) end
function M.IsDescendantOf(self, other)
	local target = other and idOf(other)
	local p = N.parent(check(self, "IsDescendantOf"))
	while p do
		if p == target then return true end
		p = N.parent(p)
	end
	return false
end
function M.IsAncestorOf(self, other) return other ~= nil and M.IsDescendantOf(other, self) end
function M.Clone(self)
	local made = wrap(N.clone(check(self, "Clone")))
	if made then copyState(self, made) end
	return made
end
function M.Destroy(self) N.destroy(check(self, "Destroy")) end
function M.Remove(self) N.setparent(check(self, "Remove"), nil) end
function M.ClearAllChildren(self)
	for _, id in N.children(check(self, "ClearAllChildren")) do N.destroy(id) end
end
function M.GetFullName(self) return N.fullname(check(self, "GetFullName")) end
function M.GetPropertyChangedSignal(self, prop)
	local id = check(self, "GetPropertyChangedSignal")
	return instSignal(id, "Changed:" .. tostring(prop))
end
-- what scripts gave an instance (attributes, tags) goes with its clone
function copyState(from, to)
	local a = attributes[idOf(from)]
	if a then
		attributes[idOf(to)] = table.clone(a)
		for name, value in a do sendState(idOf(to), "a", name, value) end
	end
	copyTags(from, to)
	local before, after = from:GetChildren(), to:GetChildren()
	local j = 1
	for _, child in before do
		local twin = after[j]
		if twin and twin.Name == child.Name and twin.ClassName == child.ClassName then copyState(child, twin); j += 1 end
	end
end
-- an instance's attributes, filled from the place file the first time they are asked for
local function attributeStore(self, method)
	local id = check(self, method)
	local a = attributes[id]
	if not a then
		a = table.clone(self.ServerAttributes)
		attributes[id] = a
	end
	return a
end
function M.GetAttribute(self, name)
	return attributeStore(self, "GetAttribute")[name]
end
function M.SetAttribute(self, name, value)
	local id = check(self, "SetAttribute")
	local a = attributeStore(self, "SetAttribute")
	a[name] = value
	sendState(id, "a", name, value)
	local s = signals[id] and signals[id]["Attr:" .. name]
	if s then s:Fire() end
end
function M.GetAttributes(self) return table.clone(attributeStore(self, "GetAttributes")) end
function M.GetAttributeChangedSignal(self, name) return instSignal(check(self, "GetAttributeChangedSignal"), "Attr:" .. name) end
function M.GetService(self, name)
	local id = N.service(tostring(name))
	if not id then error("'" .. tostring(name) .. "' is not a valid Service name", 2) end
	return wrap(id)
end
M.FindService = function(self, name) return wrap(N.service(tostring(name))) end
M.service = M.GetService
function M.Fire(self, ...)
	local id = check(self, "Fire")
	local s = signals[id] and signals[id].Event
	if s then s:Fire(...) end
end
function M.Invoke(self, ...)
	local cb = callbacks[check(self, "Invoke")]
	if not cb then error("OnInvoke is not set", 2) end
	return cb(...)
end
function M.FireClient(self, player, ...)
	local id = check(self, "FireClient")
	if not player or not idOf(player) then error("FireClient: player argument must be a Player", 2) end
	local out = encArgs({ id, idOf(player), n = 2 }, ...)
	N.fire(table.unpack(out, 1, out.n))
end
function M.FireAllClients(self, ...)
	local id = check(self, "FireAllClients")
	local out = encArgs({ id, 0, n = 2 }, ...)
	N.fire(table.unpack(out, 1, out.n))
end
function M.FireServer() error("FireServer can only be called from the client", 2) end
local function invokeClientSend(remote, player, number, ...)
	local out = encArgs({ remote, player, number, n = 3 }, ...)
	return N.invokeclient(table.unpack(out, 1, out.n))
end
local invocations, invocationCount = {}, 0
function M.InvokeClient(self, player, ...)
	local id = check(self, "InvokeClient")
	if not player or not idOf(player) then error("InvokeClient: player argument must be a Player", 2) end
	invocationCount += 1
	local number, co = invocationCount, coroutine.running()
	invocations[number] = co
	if not invokeClientSend(id, idOf(player), number, ...) then
		invocations[number] = nil
		error("InvokeClient: the player does not have this RemoteFunction", 2)
	end
	delayCall(30, function()
		if invocations[number] then invocations[number] = nil; resume(co, false, "InvokeClient timed out") end
	end)
	local results = table.pack(coroutine.yield())
	if not results[1] then error(tostring(results[2]), 2) end
	return table.unpack(results, 2, results.n)
end
function answerInvoke(number, ok, ...)
	local co = invocations[number]
	if co then invocations[number] = nil; resume(co, ok, ...) end
end
function M.InvokeServer() error("InvokeServer can only be called from the client", 2) end
function M.AddItem(self, item, lifetime)
	if not item then return end
	local id = idOf(item)
	if not id then return end
	delayCall(tonumber(lifetime) or 10, function() pcall(N.destroy, id) end)
end
M.addItem = M.AddItem
function M.LoadAnimation(self, anim)
	local track = { IsPlaying = false, Speed = 1, Length = 0, TimePosition = 0, WeightCurrent = 0, Looped = false, Animation = anim }
	track.Stopped = newSignal(); track.Ended = newSignal(); track.DidLoop = newSignal(); track.KeyframeReached = newSignal()
	function track:Play() self.IsPlaying = true end
	function track:Stop() self.IsPlaying = false; self.Stopped:Fire() end
	function track:AdjustSpeed(s) self.Speed = s end
	function track:AdjustWeight() end
	function track:GetMarkerReachedSignal() return newSignal() end
	function track:Destroy() end
	return track
end
function M.GetPlayers(self) return list(N.players()) end
M.getPlayers = M.GetPlayers
function M.GetPlayerFromCharacter(self, char)
	if not char then return nil end
	local cid = idOf(char)
	for _, pid in N.players() do
		local f, tag, v = N.get(pid, "Character")
		if f and v == cid then return wrap(pid) end
	end
	return nil
end
M.playerFromCharacter = M.GetPlayerFromCharacter
M.PlayerFromCharacter = M.GetPlayerFromCharacter
function M.GetPlayerByUserId(self, uid)
	for _, pid in N.players() do
		local f, tag, v = N.get(pid, "UserId")
		if f and v == uid then return wrap(pid) end
	end
	return nil
end
function M.GetChildrenOfClass(self, cls)
	local out = {}
	for _, id in N.children(check(self, "GetChildren")) do if N.cls(id) == cls then table.insert(out, wrap(id)) end end
	return out
end
function M.GetMouse() return nil end
function M.GetDebugId(self) return tostring(check(self, "GetDebugId")) end
function M.IsLoaded() return true end

---------------------------------------------------------------------------------------------------------------
-- DataStoreService: one JSON document per store, { key = { v = value, u = userIds, m = metadata, t = time } }.
-- Read and written whole on every call, so servers of the same experience see each other's saves.
---------------------------------------------------------------------------------------------------------------
do
	local escapes = { ['"'] = '\\"', ["\\"] = "\\\\", ["\b"] = "\\b", ["\f"] = "\\f", ["\n"] = "\\n", ["\r"] = "\\r", ["\t"] = "\\t" }
	local function quote(s) return '"' .. string.gsub(s, '[%c"\\]', function(c) return escapes[c] or string.format("\\u%04x", string.byte(c)) end) .. '"' end
	local function encode(v, out, depth)
		if depth > 100 then error("Cannot convert nested data to JSON") end
		local kind = type(v)
		if v == nil then table.insert(out, "null")
		elseif kind == "boolean" then table.insert(out, tostring(v))
		elseif kind == "number" then
			if v ~= v or v == math.huge or v == -math.huge then table.insert(out, "null")
			elseif v % 1 == 0 and math.abs(v) < 2 ^ 53 then table.insert(out, string.format("%.0f", v))
			else table.insert(out, string.format("%.17g", v)) end
		elseif kind == "string" then table.insert(out, quote(v))
		elseif kind == "table" then
			local n = #v
			local count = 0
			for _ in pairs(v) do count += 1 end
			if n > 0 and count == n then
				table.insert(out, "[")
				for i = 1, n do if i > 1 then table.insert(out, ",") end encode(v[i], out, depth + 1) end
				table.insert(out, "]")
			else
				table.insert(out, "{")
				local first = true
				for k, item in pairs(v) do
					if not first then table.insert(out, ",") end
					first = false
					table.insert(out, quote(tostring(k)) .. ":")
					encode(item, out, depth + 1)
				end
				table.insert(out, "}")
			end
		else error("Cannot store a " .. typeof(v) .. " in a data store") end
	end
	local function toJson(v) local out = {}; encode(v, out, 0); return table.concat(out) end

	local function fromJson(s)
		local at = 1
		local function skip() at = string.find(s, "[^ \t\r\n]", at) or #s + 1 end
		local function fail() error("invalid JSON at " .. at) end
		local function str()
			at += 1
			local parts = {}
			while true do
				local stop = string.find(s, '["\\]', at) or fail()
				table.insert(parts, string.sub(s, at, stop - 1))
				if string.sub(s, stop, stop) == '"' then at = stop + 1; return table.concat(parts) end
				local e = string.sub(s, stop + 1, stop + 1)
				at = stop + 2
				if e == "u" then
					local code = tonumber(string.sub(s, at, at + 3), 16) or fail()
					at += 4
					if code >= 0xD800 and code < 0xDC00 and string.sub(s, at, at + 1) == "\\u" then
						local low = tonumber(string.sub(s, at + 2, at + 5), 16) or fail()
						code = 0x10000 + (code - 0xD800) * 0x400 + (low - 0xDC00)
						at += 6
					end
					table.insert(parts, utf8.char(code))
				else
					table.insert(parts, ({ b = "\b", f = "\f", n = "\n", r = "\r", t = "\t" })[e] or e)
				end
			end
		end
		local function value(depth)
			if depth > 100 then fail() end
			skip()
			local c = string.sub(s, at, at)
			if c == '"' then return str() end
			if c == "{" or c == "[" then
				local out, close, index = {}, c == "{" and "}" or "]", 0
				at += 1
				skip()
				if string.sub(s, at, at) == close then at += 1; return out end
				while true do
					skip()
					if c == "{" then
						local key = str()
						skip()
						if string.sub(s, at, at) ~= ":" then fail() end
						at += 1
						out[key] = value(depth + 1)
					else
						index += 1
						out[index] = value(depth + 1)
					end
					skip()
					local sep = string.sub(s, at, at)
					at += 1
					if sep == close then return out end
					if sep ~= "," then fail() end
				end
			end
			for word, result in pairs({ ["true"] = true, ["false"] = false }) do
				if string.sub(s, at, at + #word - 1) == word then at += #word; return result end
			end
			if string.sub(s, at, at + 3) == "null" then at += 4; return nil end
			local first, last = string.find(s, "^-?%d+%.?%d*[eE]?[+-]?%d*", at)
			if not first then fail() end
			at = last + 1
			return tonumber(string.sub(s, first, last))
		end
		return value(0)
	end

	local memory = {}
	local function load(id)
		local text = N.dataread(id)
		if text then
			local ok, data = pcall(fromJson, text)
			if ok and type(data) == "table" then return data end
			error("DataStore is unreadable", 3)   -- never overwrite a store that cannot be read
		end
		return memory[id] and fromJson(memory[id]) or {}
	end
	local function save(id, data)
		local text = toJson(data)
		memory[id] = text
		N.datawrite(id, text)
	end
	local function info(entry)
		return {
			Version = tostring(entry.t or 0), CreatedTime = (entry.c or entry.t or 0) * 1000, UpdatedTime = (entry.t or 0) * 1000,
			GetUserIds = function() return entry.u or {} end,
			GetMetadata = function() return entry.m or {} end,
		}
	end
	local function put(data, key, value, userIds, metadata)
		local old = data[key]
		data[key] = { v = value, u = userIds, m = metadata, t = os.time(), c = old and old.c or os.time() }
		return data[key]
	end
	local function checkKey(key)
		if type(key) == "number" then key = string.format("%.0f", key) end   -- Roblox takes GetAsync(player.UserId)
		assert(type(key) == "string" and #key > 0 and #key <= 50, "DataStore keys are strings of 1 to 50 characters")
		return key
	end

	local Store = {}
	Store.__index = Store
	function Store:GetAsync(key)
		key = checkKey(key)
		local entry = load(self.id)[key]
		if not entry then return nil end
		return entry.v, info(entry)
	end
	function Store:SetAsync(key, value, userIds, options)
		key = checkKey(key)
		local data = load(self.id)
		local entry = put(data, key, value, userIds, nil)
		save(self.id, data)
		return info(entry).Version
	end
	function Store:UpdateAsync(key, transform)
		key = checkKey(key)
		local old = load(self.id)[key]
		local copy = old and load(self.id)[key]
		local value, userIds, metadata = transform(copy and copy.v, copy and info(copy))
		if value == nil then
			if old then return old.v, info(old) end
			return nil
		end
		local fresh = load(self.id)
		local entry = put(fresh, key, value, userIds, metadata)
		save(self.id, fresh)
		return entry.v, info(entry)
	end
	function Store:RemoveAsync(key)
		key = checkKey(key)
		local data = load(self.id)
		local old = data[key]
		data[key] = nil
		save(self.id, data)
		if not old then return nil end
		return old.v, info(old)
	end
	function Store:IncrementAsync(key, delta)
		return self:UpdateAsync(key, function(value) return (value or 0) + (delta or 1) end)
	end
	function Store:GetSortedAsync(ascending, pageSize, minValue, maxValue)
		local rows = {}
		for key, entry in pairs(load(self.id)) do
			if type(entry.v) == "number" and (not minValue or entry.v >= minValue) and (not maxValue or entry.v <= maxValue) then
				table.insert(rows, { key = key, value = entry.v })
			end
		end
		table.sort(rows, function(a, b)
			if a.value == b.value then return a.key < b.key end
			if ascending then return a.value < b.value end
			return a.value > b.value
		end)
		local size, at = math.clamp(pageSize or 50, 1, 100), 1
		local pages = { IsFinished = #rows <= size }
		function pages:GetCurrentPage()
			local page = {}
			for i = at, math.min(at + size - 1, #rows) do table.insert(page, rows[i]) end
			return page
		end
		function pages:AdvanceToNextPageAsync()
			assert(not self.IsFinished, "no pages left")
			at += size
			self.IsFinished = at + size > #rows
		end
		return pages
	end
	Store.OnUpdate = function() return { Disconnect = function() end } end

	local function store(kind, name, scope)
		return setmetatable({ id = kind .. "/" .. tostring(name) .. "/" .. tostring(scope or "global") }, Store)
	end
	function M.GetDataStore(_, name, scope) return store("data", name, scope) end
	function M.GetGlobalDataStore() return store("global", "", nil) end
	function M.GetOrderedDataStore(_, name, scope) return store("ordered", name, scope) end
	function M.GetRequestBudgetForRequestType() return 1000 end
	function M.JSONEncode(_, value) return toJson(value) end
	function Store.SetExperimentalFeatures() end
	function M.SetExperimentalFeatures() end
	function M.JSONDecode(_, text) return fromJson(text) end
end

-- collision groups are accepted and remembered by name; this server does not filter collisions by them
do
	local groups = { Default = true }
	function M.RegisterCollisionGroup(_, name) groups[name] = true end
	M.CreateCollisionGroup = M.RegisterCollisionGroup
	function M.UnregisterCollisionGroup(_, name) groups[name] = nil end
	function M.IsCollisionGroupRegistered(_, name) return groups[name] == true end
	local apart = {}
	local function pair(a, b) if a > b then a, b = b, a end return a .. "\0" .. b end
	function M.CollisionGroupSetCollidable(_, a, b, collidable) apart[pair(a, b)] = collidable == false or nil end
	function M.CollisionGroupsAreCollidable(_, a, b) return apart[pair(a, b)] == nil end
	function M.SetPartCollisionGroup(_, part, name) part.CollisionGroup = name end
end

-- TweenService on the server: steps numbers, vectors, colours and CFrames towards the goal along the easing style,
-- and sets the rest at the end
local function bounce(t)
	if t < 1 / 2.75 then return 7.5625 * t * t
	elseif t < 2 / 2.75 then t -= 1.5 / 2.75; return 7.5625 * t * t + 0.75
	elseif t < 2.5 / 2.75 then t -= 2.25 / 2.75; return 7.5625 * t * t + 0.9375 end
	t -= 2.625 / 2.75
	return 7.5625 * t * t + 0.984375
end
local easeIn = {
	Linear = function(t) return t end,
	Sine = function(t) return 1 - math.cos(t * math.pi / 2) end,
	Quad = function(t) return t * t end,
	Cubic = function(t) return t ^ 3 end,
	Quart = function(t) return t ^ 4 end,
	Quint = function(t) return t ^ 5 end,
	Exponential = function(t) return t == 0 and 0 or 2 ^ (10 * (t - 1)) end,
	Circular = function(t) return 1 - math.sqrt(1 - t * t) end,
	Back = function(t) return t * t * (2.70158 * t - 1.70158) end,
	Bounce = function(t) return 1 - bounce(1 - t) end,
	Elastic = function(t) if t == 0 or t == 1 then return t end return -(2 ^ (10 * (t - 1))) * math.sin((t - 1.075) * (2 * math.pi) / 0.3) end,
}
local function ease(info, t)
	local style = info and info.EasingStyle and info.EasingStyle.Name or "Quad"
	local direction = info and info.EasingDirection and info.EasingDirection.Name or "Out"
	local f = easeIn[style] or easeIn.Linear
	if direction == "In" then return f(t) elseif direction == "Out" then return 1 - f(1 - t) end
	if t < 0.5 then return f(t * 2) / 2 end
	return 1 - f((1 - t) * 2) / 2
end
function M.GetValue(_, alpha, style, direction)
	return ease({ EasingStyle = style, EasingDirection = direction }, math.clamp(alpha, 0, 1))
end
function M.Create(_, instance, info, goal)
	local completed = newSignal()
	local run = 0
	local tween = { Instance = instance, TweenInfo = info, Completed = completed }
	function tween:Play()
		run += 1
		local mine = run
		task.spawn(function()
			local duration = info and info.Time or 1
			if info and info.DelayTime and info.DelayTime > 0 then task.wait(info.DelayTime) end
			local from = {}
			for key in pairs(goal) do from[key] = instance[key] end
			local started = os.clock()
			while mine == run and os.clock() - started < duration do
				local a = ease(info, math.clamp((os.clock() - started) / duration, 0, 1))
				for key, to in pairs(goal) do
					local value, kind = from[key], typeof(to)
					if kind == "number" and type(value) == "number" then instance[key] = value + (to - value) * a
					elseif kind == "Vector3" or kind == "Color3" or kind == "CFrame" then instance[key] = value:Lerp(to, a) end
				end
				task.wait(0.05)
			end
			if mine ~= run then return end
			for key, to in pairs(goal) do instance[key] = to end
			completed:Fire(Enum.PlaybackState.Completed)
		end)
	end
	function tween:Cancel() run += 1 end
	tween.Pause = tween.Cancel
	function tween:Destroy() run += 1 end
	return tween
end

-- this is a live server, never Studio
function M.GenerateGUID(_, wrap)
	local guid = string.gsub("xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx", "[xy]", function(c) return string.format("%X", c == "x" and math.random(0, 15) or math.random(8, 11)) end)
	return wrap == false and guid or "{" .. guid .. "}"
end
function M.IsStudio() return false end
function M.GetServerTimeNow() return N.epoch() end

-- tags: the ones saved in the place plus what scripts add; players are told through RyzonStateBridge
do
	local tags = {} -- instance -> { tag = true }
	local indexed = false
	local added, removed = {}, {}
	local function store(inst)
		local set = tags[inst]
		if not set then
			set = {}
			for name in string.gmatch(inst.ServerTags or "", "%Z+") do set[name] = true end
			tags[inst] = set
		end
		return set
	end
	local function signal(map, tag)
		map[tag] = map[tag] or newSignal()
		return map[tag]
	end
	local function change(inst, tag, on)
		local set = store(inst)
		if (set[tag] == true) == on then return end
		set[tag] = on or nil
		sendState(idOf(inst), "g", tag, on)
		local s = (on and added or removed)[tag]
		if s then s:Fire(inst) end
	end
	local function pick(self, a, b) if b == nil then return self, a end return a, b end
	function M.AddTag(self, a, b) local inst, tag = pick(self, a, b); change(inst, tag, true) end
	function M.RemoveTag(self, a, b) local inst, tag = pick(self, a, b); change(inst, tag, false) end
	function M.HasTag(self, a, b) local inst, tag = pick(self, a, b); return store(inst)[tag] == true end
	function M.GetTags(self, inst)
		local out = {}
		for tag in pairs(store(inst or self)) do table.insert(out, tag) end
		return out
	end
	function M.GetTagged(_, tag)
		if not indexed then
			indexed = true
			for _, id in N.savedtagged() do store(wrap(id)) end
		end
		local out = {}
		for inst, set in pairs(tags) do
			if set[tag] and N.parent(idOf(inst)) then table.insert(out, inst) end
		end
		return out
	end
	function M.GetInstanceAddedSignal(_, tag) return signal(added, tag) end
	function M.GetInstanceRemovedSignal(_, tag) return signal(removed, tag) end
	function copyTags(from, to)
		for tag in pairs(store(from)) do change(to, tag, true) end
	end
end
function M.IsRunning() return true end
function M.IsRunMode() return false end
function M.IsServer() return true end
function M.IsClient() return false end

-- MessagingService reaches the scripts of this server only
do
	local topics = {}
	function M.SubscribeAsync(_, topic, callback)
		local list = topics[topic] or {}
		topics[topic] = list
		list[callback] = true
		return { Connected = true, Disconnect = function() list[callback] = nil end }
	end
	function M.PublishAsync(_, topic, data)
		for callback in pairs(topics[topic] or {}) do task.defer(callback, { Data = data, Sent = os.time() }) end
	end
end
function M.GetUserInfosByUserIdsAsync(_, ids)
	local out = {}
	for _, id in ipairs(ids) do table.insert(out, { Id = id, Username = "Player", DisplayName = "Player", HasVerifiedBadge = false }) end
	return out
end
function M.BindToClose(self, fn)
	assert(type(fn) == "function", "BindToClose needs a function")
	table.insert(closeFns, { fn = fn, sid = currentScript() })
end
function M.SetPrimaryPartCFrame(self, c) M.PivotTo(self, c) end
function M.GetScale(self)
	local ok, scale = pcall(function() return self.ScaleFactor end)
	return (ok and type(scale) == "number" and scale > 0) and scale or 1
end
function M.ScaleTo(self, scale)
	assert(type(scale) == "number" and scale > 0, "scale must be a positive number")
	local factor = scale / M.GetScale(self)
	if factor == 1 then return end
	local pivot = M.GetPivot(self)
	for _, part in self:GetDescendants() do
		if part:IsA("BasePart") then
			local rel = pivot:ToObjectSpace(part.CFrame)
			part.Size = part.Size * factor
			part.CFrame = pivot * (rel + rel.Position * (factor - 1))
		end
	end
	self.ScaleFactor = scale
end
-- analytics have nowhere to go on this server
for _, name in { "FireLogEvent", "FireEvent", "FireCustomEvent", "FireInGameEconomyEvent", "FirePlayerProgressionEvent",
	"LogCustomEvent", "LogEconomyEvent", "LogFunnelStepEvent", "LogOnboardingFunnelStepEvent", "LogProgressionEvent",
	"LogProgressionStartEvent", "LogProgressionCompleteEvent", "LogProgressionFailEvent" } do
	if not M[name] then M[name] = function() end end
end
-- this website has no game passes yet, so nobody owns one
function M.UserOwnsGamePassAsync() return false end
function M.PlayerOwnsAsset() return false end
-- BadgeService, against the website's badges (Badges.cs)
function M.AwardBadge(_, userId, badgeId)
	userId, badgeId = tonumber(userId), tonumber(badgeId)
	if not userId or not badgeId then error("Invalid badgeId", 2) end
	local awarded, err = N.badgeaward(userId, badgeId)
	if err then error(err, 2) end
	return awarded
end
function M.UserHasBadgeAsync(_, userId, badgeId)
	local has = N.badgehas(tonumber(userId) or 0, tonumber(badgeId) or 0)
	if has == nil then error("UserHasBadgeAsync: Internal error.", 2) end
	return has
end
M.UserHasBadge = M.UserHasBadgeAsync
function M.CheckUserBadgesAsync(_, userId, badgeIds)
	if type(badgeIds) ~= "table" then error("CheckUserBadgesAsync: badgeIds must be an array", 2) end
	local owned = {}
	for _, id in badgeIds do
		if N.badgehas(tonumber(userId) or 0, tonumber(id) or 0) then table.insert(owned, id) end
	end
	return owned
end
function M.GetBadgeInfoAsync(_, badgeId)
	local text = N.badgeinfo(tonumber(badgeId) or 0)
	if not text then error("The badgeId " .. tostring(badgeId) .. " is invalid", 2) end
	local info = fromJson(text)
	return {
		Name = info.name, Description = info.description, IconImageId = info.iconImageId or 0, IsEnabled = info.enabled ~= false,
	}
end
-- TextService / Chat filtering (ChatFilter.cs): the same filter chat goes through
local function filtered(text) return N.filtertext(tostring(text or "")) end
function M.FilterStringAsync(self, text, fromUserId, context)
	if type(text) ~= "string" then error("Argument 1 missing or nil", 2) end
	-- Chat:FilterStringAsync(text, fromPlayer, toPlayer) returns the string itself
	if type(fromUserId) == "userdata" then return filtered(text) end
	local clean = filtered(text)
	local result = { ClassName = "TextFilterResult", Name = "TextFilterResult" }
	function result.GetChatForUserAsync() return clean end
	function result.GetNonChatStringForBroadcastAsync() return clean end
	function result.GetNonChatStringForUserAsync() return clean end
	function result.IsA(_, c) return c == "TextFilterResult" or c == "Instance" end
	function result.Destroy() end
	return result
end
function M.FilterStringForBroadcast(_, text) return filtered(text) end
-- a picture the client resolves itself
function M.GetUserThumbnailAsync(_, userId, kind, size)
	local px = tonumber(string.match(tostring(size), "(%d+)x%d+")) or 420
	local shape = string.find(tostring(kind), "HeadShot") and "AvatarHeadShot" or (string.find(tostring(kind), "Bust") and "AvatarBust" or "Avatar")
	return string.format("rbxthumb://type=%s&id=%.0f&w=%d&h=%d", shape, userId, px, px), true
end
function M.GetNameFromUserIdAsync(self, userId)
	for _, player in M.GetPlayers(self) do
		if player.UserId == userId then return player.Name end
	end
	local name = N.username(tonumber(userId) or 0)
	if name then return name end
	error("Players:GetNameFromUserIdAsync() failed: Unknown user")
end
-- players in this server first, then the website
function M.GetUserIdFromNameAsync(self, name)
	for _, player in M.GetPlayers(self) do
		if string.lower(player.Name) == string.lower(tostring(name)) then return player.UserId end
	end
	local id = N.userid(tostring(name))
	if id then return id end
	error("Players:GetUserIdFromNameAsync() failed: Unknown user")
end

-- MemoryStoreService: this server's own memory
do
	local maps, queues = {}, {}
	local function map()
		local items, m = {}, {}
		local function live(key) local it = items[key]; if it and it.expires <= os.clock() then items[key] = nil; return nil end return it end
		function m:GetAsync(key) local it = live(key); return it and it.value, it and it.sortKey end
		function m:SetAsync(key, value, expiration, sortKey)
			local had = live(key) ~= nil
			items[key] = { value = value, sortKey = sortKey, expires = os.clock() + (tonumber(expiration) or 0) }
			return not had
		end
		function m:RemoveAsync(key) items[key] = nil end
		function m:UpdateAsync(key, transform, expiration)
			local it = live(key)
			local value, sortKey = transform(it and it.value, it and it.sortKey)
			if value ~= nil then m:SetAsync(key, value, expiration, sortKey) end
			return value, sortKey
		end
		function m:GetRangeAsync(_, count)
			local out = {}
			for key in pairs(items) do local it = live(key); if it then table.insert(out, { key = key, value = it.value, sortKey = it.sortKey }) end end
			table.sort(out, function(x, y) return x.key < y.key end)
			while #out > (count or 100) do table.remove(out) end
			return out
		end
		return m
	end
	function M.GetSortedMap(_, name) maps[name] = maps[name] or map(); return maps[name] end
	function M.GetHashMap(_, name) maps["#" .. name] = maps["#" .. name] or map(); return maps["#" .. name] end
	function M.GetQueue(_, name)
		if queues[name] then return queues[name] end
		local list, reads, count, q = {}, {}, 0, {}
		function q:AddAsync(value, expiration) table.insert(list, { value = value, expires = os.clock() + (tonumber(expiration) or 0), hidden = 0 }) end
		function q:ReadAsync(wanted)
			local values, found = {}, {}
			for _, it in ipairs(list) do
				if #found < (wanted or 1) and it.expires > os.clock() and it.hidden <= os.clock() then
					it.hidden = os.clock() + 30; table.insert(found, it); table.insert(values, it.value)
				end
			end
			if #found == 0 then return {}, nil end
			count += 1; reads[tostring(count)] = found
			return values, tostring(count)
		end
		function q:RemoveAsync(id)
			for _, it in ipairs(reads[id] or {}) do local at = table.find(list, it); if at then table.remove(list, at) end end
			reads[id] = nil
		end
		queues[name] = q
		return q
	end
end
-- no navigation mesh: a straight walk is a path, anything in the way is NoPath
function M.CreatePath()
	local waypoints = {}
	local path = { Status = Enum.PathStatus.NoPath, Blocked = newSignal(), Unblocked = newSignal() }
	function path:ComputeAsync(from, to)
		table.clear(waypoints)
		local hit = GLOBALS.workspace:Raycast(from + GLOBALS.Vector3.new(0, 2, 0), to - from)
		if hit and (hit.Position - to).Magnitude > 4 then self.Status = Enum.PathStatus.NoPath; return end
		local steps = math.max(1, math.ceil((to - from).Magnitude / 4))
		for i = 0, steps do
			table.insert(waypoints, { Position = from + (to - from) * (i / steps), Action = Enum.PathWaypointAction.Walk, Label = "" })
		end
		self.Status = Enum.PathStatus.Success
	end
	function path:GetWaypoints() return table.clone(waypoints) end
	function path:Destroy() end
	return path
end
function M.ReserveServer() local guid = M.GenerateGUID(nil, false); return guid, 0 end
function M.GetProductInfo(_, id)
	return { AssetId = id, ProductId = id, Name = "Unknown", Description = "", PriceInRobux = 0, IsForSale = false,
		Creator = { Id = 0, Name = "", CreatorType = "User" } }
end
function M.PlayerOwnsAsset() return false end
function M.GetPolicyInfoForPlayerAsync()
	return { ArePaidRandomItemsRestricted = false, AllowedExternalLinkReferences = {}, IsPaidItemTradingAllowed = false,
		IsSubjectToChinaPolicies = false, AreAdsAllowed = false }
end
function M.GetRankInGroup() return 0 end
function M.GetRoleInGroup() return "Guest" end
function M.IsInGroup() return false end

-- Methods implemented by the host
local NATIVE = { "TakeDamage", "BreakJoints", "MakeJoints", "GetMass", "Play", "Stop", "Pause", "Resume", "LoadCharacter",
	"Kick", "FindPartOnRay", "FindPartOnRayWithIgnoreList", "FindPartOnRayWithWhitelist", "Raycast", "MoveTo", "Move",
	"PivotTo", "GetPivot", "GetModelCFrame", "GetPrimaryPartCFrame", "GetExtentsSize", "GetModelSize", "TranslateBy",
	"SetNetworkOwner", "GetNetworkOwner", "SetNetworkOwnershipAuto", "CanSetNetworkOwnership", "ApplyImpulse",
	"ApplyAngularImpulse", "EquipTool", "UnequipTools", "ChangeState", "GetState", "SetStateEnabled", "GetTouchingParts",
	"GetConnectedParts", "GetRootPart", "Resize", "BreakJoints", "GetJoints", "IsGrounded", "GetVelocityAtPosition",
	"AddAccessory", "RemoveAccessories", "GetAccessories", "BuildRigFromAttachments", "GetPartsInPart",
	"GetPartBoundsInRadius", "GetPartBoundsInBox", "FindPartsInRegion3", "GetLimb", "GetBodyPartR15", "ApplyDescription",
	"SetMinutesAfterMidnight", "GetMinutesAfterMidnight", "GetTeams", "GetCharacterAppearanceAsync", "Lock", "Unlock" }
for _, name in NATIVE do
	M[name] = function(self, ...)
		local id = check(self, name)
		local out = encArgs({ id, name, n = 2 }, ...)
		local r = table.pack(N.call(table.unpack(out, 1, out.n)))
		if r[1] == "nomethod" then error(name .. " is not a valid member of " .. N.cls(id), 2) end
		return decAll(r, 2)
	end
end
-- nothing is sold here: a prompt a server script asks for is only noted
for _, name in { "PromptGamePassPurchase", "PromptProductPurchase", "PromptPurchase", "PromptBundlePurchase", "PromptPremiumPurchase" } do
	if not M[name] then M[name] = function() log(0, name .. ": purchases are not available on this server") end end
end
-- the day and night cycle many games drive through these
function M.GetMinutesAfterMidnight(self) return self.ClockTime * 60 end
function M.SetMinutesAfterMidnight(self, minutes) self.ClockTime = (minutes % 1440) / 60 end
-- lowercase aliases of every method
local aliases = {}
for k, v in M do
	local lower = string.lower(string.sub(k, 1, 1)) .. string.sub(k, 2)
	if M[lower] == nil then aliases[lower] = v end
end
for k, v in aliases do M[k] = v end

local CALLBACK_PROPS = { OnServerInvoke = true, OnInvoke = true, OnClientInvoke = true }

local SHARED_NAMES = {
	Fire = { BindableEvent = true }, Invoke = { BindableFunction = true }, Hit = {}, Play = { Sound = true }, Stop = { Sound = true },
	Close = {}, Event = { BindableEvent = true }, Completed = {}, Selected = {}, Ended = { Sound = true },
}
InstMT.__index = function(self, key)
	local id = idOf(self)
	if type(key) ~= "string" then error("invalid key to Instance: " .. tostring(key), 2) end
	if key == "Parent" or key == "parent" then return wrap(N.parent(id)) end
	if (key == "Part0" or key == "Part1") and N.cls(id) == "WeldConstraint" then key ..= "Internal" end
	-- a child called "Fire" or "Hit" is the child, unless the class really has a member of that name
	local owners = SHARED_NAMES[key]
	if owners and not owners[N.cls(id)] then
		local child = N.find(id, key, false)
		if child then return wrap(child) end
	end
	local m = M[key]
	if m then return m end
	if EVENTS[key] then return instSignal(id, key) end
	local ck = cap(key)
	if EVENTS[ck] then return instSignal(id, ck) end
	if CALLBACK_PROPS[key] then return callbacks[id] end
	local r = table.pack(N.get(id, key))
	if r[1] then return (dec(r, 2)) end
	local c = N.find(id, key, false)
	if c then return wrap(c) end
	return nil
end

InstMT.__newindex = function(self, key, value)
	local id = idOf(self)
	if key == "Parent" or key == "parent" then
		local pid = nil
		if value ~= nil then
			pid = idOf(value)
			if not pid then error("Parent must be an Instance", 2) end
		end
		N.setparent(id, pid)
		return
	end
	if CALLBACK_PROPS[key] then callbacks[id] = value return end
	if (key == "Part0" or key == "Part1") and N.cls(id) == "WeldConstraint" then key ..= "Internal" end
	local out = { id, key, n = 2 }
	enc(out, value)
	N.set(table.unpack(out, 1, out.n))
end

InstMT.__tostring = function(self) return N.name(idOf(self)) end

local Instance = {}
function Instance.new(className, parent)
	local id = N.new(tostring(className))
	local inst = wrap(id)
	if parent ~= nil then inst.Parent = parent end
	return inst
end

---------------------------------------------------------------------------------------------------------------
-- Globals and host entry points
---------------------------------------------------------------------------------------------------------------

local game = wrap(N.game())
GLOBALS.game = game
GLOBALS.Game = game
GLOBALS.workspace = wrap(N.service("Workspace"))
GLOBALS.Workspace = GLOBALS.workspace
GLOBALS.Instance = Instance
GLOBALS.Vector3 = Vector3
GLOBALS.Vector2 = Vector2
GLOBALS.CFrame = CFrame
GLOBALS.Color3 = Color3
GLOBALS.BrickColor = BrickColor
GLOBALS.UDim = UDim
GLOBALS.UDim2 = UDim2
GLOBALS.Ray = Ray
GLOBALS.Enum = Enum
GLOBALS.shared = {}
GLOBALS.NumberRange = { new = numberRange }
local function sequence(a, b)
	if type(a) == "table" and a[1] then return { Keypoints = a } end
	return { Keypoints = { { Time = 0, Value = a, Envelope = 0 }, { Time = 1, Value = if b == nil then a else b, Envelope = 0 } } }
end
GLOBALS.NumberSequence = { new = sequence }
GLOBALS.ColorSequence = { new = sequence }
GLOBALS.NumberSequenceKeypoint = { new = function(t, v) return { Time = t, Value = v } end }
GLOBALS.ColorSequenceKeypoint = { new = function(t, v) return { Time = t, Value = v } end }
GLOBALS.Region3 = { new = function(a, b) return { CFrame = cf((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2), Size = b - a, Min = a, Max = b } end }
GLOBALS.PhysicalProperties = { new = function(...) return { ... } end }
GLOBALS.TweenInfo = { new = function(t, s, d, rc, rev, dl) return { Time = t or 1, EasingStyle = s, EasingDirection = d, RepeatCount = rc or 0, Reverses = rev or false, DelayTime = dl or 0 } end }
GLOBALS.RaycastParams = { new = function() return { FilterDescendantsInstances = {}, FilterType = Enum.RaycastFilterType.Exclude, IgnoreWater = false } end }
GLOBALS.OverlapParams = GLOBALS.RaycastParams
do
	local DT = { __type = "DateTime" }
	local MONTHS = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" }
	local function fromMillis(ms)
		ms = math.floor(ms)
		return setmetatable({ UnixTimestamp = math.floor(ms / 1000), UnixTimestampMillis = ms }, DT)
	end
	local function fromParts(y, mo, d, h, mi, s, ms)
		return fromMillis(os.time({ year = y or 1970, month = mo or 1, day = d or 1, hour = h or 0, min = mi or 0, sec = s or 0 }) * 1000 + (ms or 0))
	end
	local function parts(self)
		local t = os.date("!*t", self.UnixTimestamp)
		return { Year = t.year, Month = t.month, Day = t.day, Hour = t.hour, Minute = t.min, Second = t.sec, Millisecond = self.UnixTimestampMillis % 1000 }
	end
	-- the format tokens games commonly use; the server keeps no locales, and its local time is UTC
	local function format(self, pattern)
		local p = parts(self)
		local values = {
			YYYY = string.format("%04d", p.Year), YY = string.format("%02d", p.Year % 100),
			MMMM = MONTHS[p.Month], MMM = string.sub(MONTHS[p.Month], 1, 3), MM = string.format("%02d", p.Month), M = tostring(p.Month),
			DD = string.format("%02d", p.Day), D = tostring(p.Day),
			HH = string.format("%02d", p.Hour), H = tostring(p.Hour),
			hh = string.format("%02d", (p.Hour + 11) % 12 + 1), h = tostring((p.Hour + 11) % 12 + 1),
			mm = string.format("%02d", p.Minute), m = tostring(p.Minute), ss = string.format("%02d", p.Second), s = tostring(p.Second),
			A = p.Hour < 12 and "AM" or "PM", a = p.Hour < 12 and "am" or "pm",
		}
		local out, i = {}, 1
		while i <= #pattern do
			local c = string.sub(pattern, i, i)
			local run = 1
			while string.sub(pattern, i + run, i + run) == c do run += 1 end
			local token = string.rep(c, run)
			table.insert(out, values[token] or token)
			i += run
		end
		return table.concat(out)
	end
	local methods = {
		ToUniversalTime = parts, ToLocalTime = parts,
		ToIsoDate = function(self) return os.date("!%Y-%m-%dT%H:%M:%SZ", self.UnixTimestamp) end,
		FormatUniversalTime = format, FormatLocalTime = format,
	}
	DT.__index = methods
	DT.__eq = function(a, b) return a.UnixTimestampMillis == b.UnixTimestampMillis end
	DT.__lt = function(a, b) return a.UnixTimestampMillis < b.UnixTimestampMillis end
	DT.__le = function(a, b) return a.UnixTimestampMillis <= b.UnixTimestampMillis end
	TYPES[DT] = "DateTime"
	GLOBALS.DateTime = {
		now = function() return fromMillis(N.epoch() * 1000) end,
		fromUnixTimestamp = function(s) return fromMillis(s * 1000) end,
		fromUnixTimestampMillis = fromMillis,
		fromUniversalTime = fromParts, fromLocalTime = fromParts,
		fromIsoDate = function(text)
			local y, mo, d, h, mi, s = string.match(text, "^(%d+)-(%d+)-(%d+)[T ]?(%d*):?(%d*):?(%d*)")
			if not y then return nil end
			return fromParts(tonumber(y), tonumber(mo), tonumber(d), tonumber(h) or 0, tonumber(mi) or 0, tonumber(s) or 0)
		end,
	}
end
local sharedG = {}
GLOBALS._G = sharedG

local moduleCache = {}
function GLOBALS.require(m)
	if type(m) == "number" then
		-- modules published on Roblox are not run here: the caller gets something inert it can call
		log(0, "require(" .. m .. "): published modules are not run by this server")
		return setmetatable({}, { __call = function() end })
	end
	local id = m and idOf(m)
	if not id or N.cls(id) ~= "ModuleScript" then error("Attempted to call require with invalid argument(s).", 2) end
	local cached = moduleCache[id]
	if cached then
		if cached.loading then error("Requested module was required recursively", 2) end
		return cached.value
	end
	cached = { loading = true }
	moduleCache[id] = cached
	local env = setmetatable({ script = m }, { __index = GLOBALS })
	local fn, err = N.loadscript(id, env)
	if not fn then
		moduleCache[id] = nil
		error("Requested module experienced an error while loading: " .. tostring(err), 2)
	end
	local sid = currentScript()
	local ok, value = pcall(fn)
	if not ok then
		moduleCache[id] = nil
		error("Requested module experienced an error while loading: " .. tostring(value), 2)
	end
	cached.loading = false
	cached.value = value
	return value
end

local function runScript(sid)
	deadScripts[sid] = nil
	local env = setmetatable({ script = wrap(sid) }, { __index = GLOBALS })
	local fn, err = N.loadscript(sid, env)
	if not fn then
		N.log(2, scriptLabel(sid) .. ": " .. tostring(err))
		return
	end
	spawnThread(fn, sid)
end

local function stopScript(sid)
	deadScripts[sid] = true
	local conns = scriptConns[sid]
	if conns then
		for _, c in conns do c:Disconnect() end
		scriptConns[sid] = nil
	end
end

-- Seat::createSeatWeldInternal: a Weld named SeatWeld from the seat's top face to the character's root part
local function seatCreate(seat, player, humanoid)
	if typeof(humanoid) ~= "Instance" or not humanoid:IsA("Humanoid") then return end
	local character = humanoid.Parent
	if not character or character ~= player.Character or humanoid.Health <= 0 then return end
	if seat.Disabled or seat:FindFirstChild("SeatWeld") then return end
	local ok, current = pcall(function() return humanoid.SeatPart end)
	if ok and current then return end
	local root = character:FindFirstChild("HumanoidRootPart") or character:FindFirstChild("Torso")
	if not root then return end
	local turn = CFrame.Angles(-math.pi / 2, 0, 0)
	local r15 = character:FindFirstChild("LowerTorso") ~= nil
	local drop = r15 and (root.Size.Y / 2 + math.max(humanoid.HipHeight, 0) * 0.5) or 1.5
	local weld = Instance.new("Weld")
	weld.Name = "SeatWeld"
	weld.Part0 = seat
	weld.Part1 = root
	weld.C0 = CFrame.new(0, seat.Size.Y / 2, 0) * turn
	weld.C1 = CFrame.new(0, -drop, 0) * turn
	weld.Parent = seat
	pcall(function() seat.Occupant = humanoid end)
	pcall(function() humanoid.Sit = true end)
end

local function seatDestroy(seat, player)
	local weld = seat:FindFirstChild("SeatWeld")
	if not weld then return end
	local part = weld.Part1
	if part and player.Character and not part:IsDescendantOf(player.Character) then return end
	weld:Destroy()
	pcall(function() seat.Occupant = nil end)
	local humanoid = player.Character and player.Character:FindFirstChildOfClass("Humanoid")
	if humanoid then pcall(function() humanoid.Sit = false end) end
end

function __dispatch(kind, a, b, ...)
	if kind == "humanoid" then
		local humanoid = wrap(a)
		local player, tool = decAll(table.pack(...), 1)
		if not humanoid or not player or humanoid.Parent ~= player.Character then return end
		spawnThread(function()
			if b == "ServerEquipTool" then
				if typeof(tool) == "Instance" and tool:IsA("Tool") and tool:IsDescendantOf(player) then humanoid:EquipTool(tool) end
			else
				if b == "ServerBreakJoints" then pcall(function() humanoid.Parent:BreakJoints() end) end
				humanoid.Health = 0
			end
		end, nil)
		return
	end
	if kind == "seat" then
		local seat = wrap(a)
		local player, humanoid = decAll(table.pack(...), 1)
		if not seat or not player then return end
		spawnThread(function()
			if b == "create" then seatCreate(seat, player, humanoid) else seatDestroy(seat, player) end
		end, nil)
		return
	end
	if kind == "clientreply" then
		answerInvoke(a, b == "ok", decAll(table.pack(...), 1))
		return
	end
	if kind == "ev" then
		local s = signals[a]
		if not s then return end
		local sig = s[b]
		if sig then sig:Fire(decAll(table.pack(...), 1)) end
	elseif kind == "run" then
		runScript(a)
	elseif kind == "stop" then
		stopScript(a)
	elseif kind == "gone" then
		signals[a] = nil
		callbacks[a] = nil
		attributes[a] = nil
		proxies[a] = nil
	elseif kind == "invoke" then
		-- a = remote id; ... = player, peer, invocation id, arguments (all tagged)
		local packed = table.pack(...)
		local player, i = dec(packed, 1)
		local peer, i2 = dec(packed, i)
		local invId, i3 = dec(packed, i2)
		local cb = callbacks[a]
		spawnThread(function()
			local results
			if not cb then
				results = table.pack(false, "OnServerInvoke is not set")
			else
				results = table.pack(pcall(cb, player, decAll(packed, i3)))
			end
			local out = { a, peer, invId, results[1], n = 4 }
			if results[1] then
				for k = 2, results.n do enc(out, results[k]) end
			else
				out[5] = tostring(results[2]); out.n = 5
			end
			N.invokereply(table.unpack(out, 1, out.n))
		end, nil)
	end
end

function __close()
	local fns = closeFns
	closeFns = {}
	for _, item in fns do spawnThread(item.fn, item.sid) end
end

function __step(t, dt)
	now = t
	currentDt = dt
	if #deferred > 0 then
		local d = deferred
		deferred = {}
		for _, item in d do
			if item.co then resume(item.co, table.unpack(item.args, 1, item.args.n))
			else spawnThread(item.fn, item.sid) end
		end
	end
	if #sleepers > 0 then
		local due = {}
		local keep = {}
		for _, s in sleepers do
			if s.at <= now then table.insert(due, s) else table.insert(keep, s) end
		end
		sleepers = keep
		table.sort(due, function(x, y) return x.at < y.at end)
		for _, s in due do resume(s.co) end
	end
	local rs = N.service("RunService")
	local s = signals[rs]
	if s then
		if s.Stepped then s.Stepped:Fire(now, dt) end
		if s.PreSimulation then s.PreSimulation:Fire(dt) end
		if s.Heartbeat then s.Heartbeat:Fire(dt) end
		if s.PostSimulation then s.PostSimulation:Fire(dt) end
	end
end

function __stats()
	local n = 0
	for _ in proxies do n += 1 end
	return #sleepers, n
end
