-- AdService / CaptureService / VoiceChatService / MessageBusService requests / StyleSheet.

__registerMethods("AdService", {
	GetAdTeleportInfo = function() return 0, 0 end, -- sourceUniverseId, destinationUniverseId
	ShowDynamicEudsaDisclosure = function() end,
	GetAdAvailabilityNowAsync = function() return Enum.AdAvailabilityResult and Enum.AdAvailabilityResult.NotAvailable or nil end,
})

__registerMethods("CaptureService", {
	RetrieveCaptures = function() return {} end,
	GetCaptureFilePathAsync = function() return "" end,
})

__registerMethods("VoiceChatService", {
	IsVoiceEnabledForUserIdAsync = function(_, userId)
        return type(__voiceEligibility) == "function" and __voiceEligibility(userId) == true
    end,
})

-- Request/response over the message bus: nothing answers on the server, so requests resolve to nil.
__registerMethods("MessageBusService", {
	MakeRequest = function() return { Start = function(_, callback) if callback then task.defer(callback, false, nil) end end } end,
	Call = function() return nil end,
})

__registerMethods("StyleSheet", {
	SetDerives = function(self, derives) self.__derives = derives end,
	GetDerives = function(self) return self.__derives or {} end,
})

-- Engine HTTP requests return a request object whose Start(callback) reports the response.
__registerMethods("HttpService", {
	RequestInternal = function()
		return {
			Start = function(_, callback)
				if callback then task.defer(callback, false, { StatusCode = 0, StatusMessage = "offline", Body = "" }) end
			end,
			Cancel = function() end,
		}
	end,
})

__registerMethods("Instance", {
	ResetPropertyToDefault = function(self, property) self[property] = nil end,
})

-- LinkingService: deep-link URL registration (Lua side registers handlers; nothing opens URLs here).
__registerMethods("LinkingService", {
	RegisterLuaUrl = function() end,
	DetectUrl = function() return false end,
	GetLastLuaUrl = function() return "" end,
	OpenUrl = function() end,
	SupportsSwitchToSettingsApp = function() return false end,
	IsUrlRegistered = function() return false end,
})

-- Styling (StyleRule / StyleSheet): the server keeps the rules; nothing is rendered here.
local styleProperties = setmetatable({}, { __mode = "k" })
local styleRules = setmetatable({}, { __mode = "k" })
__registerMethods("StyleRule", {
	SetProperty = function(self, name, value)
		styleProperties[self] = styleProperties[self] or {}
		styleProperties[self][name] = value
	end,
	SetProperties = function(self, properties)
		styleProperties[self] = styleProperties[self] or {}
		for name, value in pairs(properties or {}) do styleProperties[self][name] = value end
	end,
	GetProperty = function(self, name) return (styleProperties[self] or {})[name] end,
	GetProperties = function(self) return table.clone(styleProperties[self] or {}) end,
})
__registerMethods("StyleBase", {
	GetStyleRules = function(self) return table.clone(styleRules[self] or {}) end,
	SetStyleRules = function(self, rules) styleRules[self] = table.clone(rules or {}) end,
	InsertStyleRule = function(self, rule, index)
		styleRules[self] = styleRules[self] or {}
		table.insert(styleRules[self], index or #styleRules[self] + 1, rule)
	end,
})
