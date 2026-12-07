namespace RyzonRCC.Protocol;

/// <summary>
/// Property type codes matching Roblox 0.712 NetworkSchemaDefinition v3.
/// </summary>
public static class PropType
{
    public const byte String = 2;
    public const byte ProtectedString = 6;
    public const byte Enum = 7;
    public const byte BinaryString = 8;
    public const byte Bool = 9;
    public const byte Int = 10;
    public const byte Float = 11;
    public const byte Double = 12;
    public const byte UDim = 13;
    public const byte UDim2 = 14;
    public const byte BrickColor = 18;
    public const byte Color3 = 19;
    public const byte Color3uint8 = 20;
    public const byte Vector2 = 21;
    public const byte Vector3 = 22;
    public const byte CFrame = 27;
    public const byte Ref = 28;
    public const byte Tuple = 29;
    public const byte ValueArray = 30;
    public const byte ValueTable = 31;
    public const byte ValueMap = 32;
    public const byte ContentId = 33;
    public const byte NetworkOwnerV3 = 34;
    public const byte NumberRange = 37;
    public const byte Rect2D = 38;
    public const byte Int64 = 44;
    /// <summary>RBX::DateTime: 8 bytes little-endian, Unix milliseconds.</summary>
    public const byte DateTime = 48;
    /// <summary>A Luau buffer as a remote argument: a flag byte (0 = stored), varint length, bytes.</summary>
    public const byte Buffer = 56;
    public const byte ProtectedStringBytecode = 47;
    public const byte CachedName = 49;
    public const byte ReplicationPV = 57;
    public const byte Content = 61;
}

public sealed record SchemaProp(byte LocalIndex, ushort GlobalIndex, string Name, byte Type, ushort? EnumId);
public sealed record SchemaEventArg(byte Type, ushort? EnumId);
public sealed record SchemaEvent(ushort GlobalIndex, string ClassName, string Name, List<SchemaEventArg> Args);

public sealed class SchemaClass
{
    public ushort Id { get; }
    public string Name { get; }
    public List<SchemaProp> Props { get; } = new();
    public Dictionary<string, SchemaProp> PropByName { get; } = new(StringComparer.Ordinal);
    public List<SchemaEvent> Events { get; } = new();
    public Dictionary<string, SchemaEvent> EventByName { get; } = new(StringComparer.Ordinal);
    public ushort CFrameGlobalProp { get; set; } = 0xFFFF;
    public ushort? PhysicsRepRootPartGlobalProp { get; set; }
    public ushort? ReplicationPVGlobalProp { get; set; }

    public SchemaClass(ushort id, string name) { Id = id; Name = name; }

    public byte PropIdx(string name) => PropByName[name].LocalIndex;
    public ushort GlobalPropIdx(string name) => PropByName[name].GlobalIndex;
    public ushort GlobalEventIdx(string name) => EventByName[name].GlobalIndex;
}

/// <summary>
/// Builds a clean, self-consistent 0.712 NetworkSchemaDefinition v3 (packet 0x97)
/// with positional class, property, and enum IDs guaranteed to match serialization.
/// </summary>
public sealed class NetSchema
{
    readonly List<string> _enums = new();
    readonly Dictionary<string, ushort> _enumIds = new(StringComparer.Ordinal);
    readonly List<SchemaClass> _classes = new();
    readonly Dictionary<string, SchemaClass> _classByName = new(StringComparer.Ordinal);
    readonly Dictionary<ushort, SchemaProp> _propByGlobalId = new();
    readonly Dictionary<ushort, SchemaEvent> _eventByGlobalId = new();
    int _totalProps;
    int _totalEvents;

    public byte[] Packet97 { get; }

    public NetSchema()
    {
        BuildAll();
        Packet97 = SerializePacket97();
    }

    public SchemaClass Get(string name) => _classByName[name];
    public bool TryGet(string name, out SchemaClass cls) => _classByName.TryGetValue(name, out cls!);
    public bool TryGetProp(ushort globalId, out SchemaProp prop) => _propByGlobalId.TryGetValue(globalId, out prop!);
    public bool TryGetEvent(ushort globalId, out SchemaEvent ev) => _eventByGlobalId.TryGetValue(globalId, out ev!);
    public bool TryGetById(ushort classId, out SchemaClass cls)
    {
        cls = classId < _classes.Count ? _classes[classId] : null!;
        return cls is not null;
    }
    /// <summary>Parent travels as a 0x03 property update whose id is one past the last schema property.</summary>
    public ushort ParentPropId => (ushort)_totalProps;

    /// <summary>An enum's name by its id in this schema, and back: an EnumItem in a remote carries the id.</summary>
    public string? EnumName(ushort id) => id < _enums.Count ? _enums[id] : null;
    public bool TryGetEnumId(string name, out ushort id) => _enumIds.TryGetValue(name, out id);

    ushort EnumId(string name)
    {
        if (_enumIds.TryGetValue(name, out var id)) return id;
        id = (ushort)_enums.Count;
        _enums.Add(name);
        _enumIds[name] = id;
        return id;
    }

    SchemaClass AddClass(string name, Action<ClassBuilder>? configure = null)
    {
        var cls = new SchemaClass((ushort)_classes.Count, name);
        _classes.Add(cls);
        _classByName[name] = cls;
        var cb = new ClassBuilder(this, cls);
        configure?.Invoke(cb);
        // Common Instance properties at the end
        cb.Add("Archivable", PropType.Bool);
        cb.Add("Name", PropType.CachedName);
        cb.Add("numExpectedDirectChildren", PropType.Int);
        return cls;
    }

    sealed class ClassBuilder(NetSchema owner, SchemaClass cls)
    {
        public void Add(string propName, byte type, string? enumName = null)
        {
            if (cls.PropByName.ContainsKey(propName)) return;
            ushort? eid = type == PropType.Enum ? owner.EnumId(enumName!) : null;
            var sp = new SchemaProp((byte)cls.Props.Count, (ushort)owner._totalProps++, propName, type, eid);
            cls.Props.Add(sp);
            cls.PropByName[propName] = sp;
            owner._propByGlobalId[sp.GlobalIndex] = sp;
            if (propName == "CFrame" && type == PropType.CFrame) cls.CFrameGlobalProp = sp.GlobalIndex;
            if (propName == "PhysicsRepRootPart") cls.PhysicsRepRootPartGlobalProp = sp.GlobalIndex;
            if (propName == "ReplicationPV") cls.ReplicationPVGlobalProp = sp.GlobalIndex;
        }

        public void AddEvent(string eventName, params (byte Type, string? EnumName)[] args)
        {
            if (cls.EventByName.ContainsKey(eventName)) return;
            var argList = new List<SchemaEventArg>(args.Length);
            foreach (var (t, en) in args)
            {
                ushort? eid = t == PropType.Enum ? owner.EnumId(en!) : null;
                argList.Add(new SchemaEventArg(t, eid));
            }
            var ev = new SchemaEvent((ushort)owner._totalEvents++, cls.Name, eventName, argList);
            cls.Events.Add(ev);
            cls.EventByName[eventName] = ev;
            owner._eventByGlobalId[ev.GlobalIndex] = ev;
        }

        public void AddBasePartProps()
        {
            Add("Anchored", PropType.Bool);
            Add("BackSurface", PropType.Enum, "SurfaceType");
            Add("BottomSurface", PropType.Enum, "SurfaceType");
            Add("CFrame", PropType.CFrame);
            Add("CanCollide", PropType.Bool);
            Add("CanQuery", PropType.Bool);
            Add("CanTouch", PropType.Bool);
            Add("CastShadow", PropType.Bool);
            Add("Color3uint8", PropType.Color3uint8);
            Add("FrontSurface", PropType.Enum, "SurfaceType");
            Add("LeftSurface", PropType.Enum, "SurfaceType");
            Add("Locked", PropType.Bool);
            Add("Massless", PropType.Bool);
            Add("Material", PropType.Enum, "Material");
            Add("NetworkIsSleeping", PropType.Bool);
            Add("NetworkOwnerV3", PropType.NetworkOwnerV3);
            Add("NetworkOwnershipRule", PropType.Enum, "NetworkOwnership");
            Add("PhysicsRepRootPart", PropType.Ref);
            Add("Reflectance", PropType.Float);
            Add("ReplicationPV", PropType.ReplicationPV);
            Add("RightSurface", PropType.Enum, "SurfaceType");
            Add("RotVelocity", PropType.Vector3);
            Add("TopSurface", PropType.Enum, "SurfaceType");
            Add("Transparency", PropType.Float);
            Add("Velocity", PropType.Vector3);
            Add("size", PropType.Vector3);
        }

        public void AddGuiObjectProps()
        {
            Add("Active", PropType.Bool);
            Add("AnchorPoint", PropType.Vector2);
            Add("AutomaticSize", PropType.Enum, "AutomaticSize");
            Add("BackgroundColor3", PropType.Color3);
            Add("BackgroundTransparency", PropType.Float);
            Add("BorderColor3", PropType.Color3);
            Add("BorderMode", PropType.Enum, "BorderMode");
            Add("BorderSizePixel", PropType.Int);
            Add("ClipsDescendants", PropType.Bool);
            Add("Draggable", PropType.Bool);
            Add("Interactable", PropType.Bool);
            Add("LayoutOrder", PropType.Int);
            Add("Position", PropType.UDim2);
            Add("Rotation", PropType.Float);
            Add("Selectable", PropType.Bool);
            Add("Size", PropType.UDim2);
            Add("SizeConstraint", PropType.Enum, "SizeConstraint");
            Add("Visible", PropType.Bool);
            Add("ZIndex", PropType.Int);
        }

        public void AddTextProps()
        {
            Add("LineHeight", PropType.Float);
            Add("MaxVisibleGraphemes", PropType.Int);
            Add("RichText", PropType.Bool);
            Add("Text", PropType.String);
            Add("TextColor3", PropType.Color3);
            Add("TextScaled", PropType.Bool);
            Add("TextSize", PropType.Float);
            Add("TextStrokeColor3", PropType.Color3);
            Add("TextStrokeTransparency", PropType.Float);
            Add("TextTransparency", PropType.Float);
            Add("TextTruncate", PropType.Enum, "TextTruncate");
            Add("TextWrapped", PropType.Bool);
            Add("TextXAlignment", PropType.Enum, "TextXAlignment");
            Add("TextYAlignment", PropType.Enum, "TextYAlignment");
        }

        public void AddImageProps()
        {
            Add("Image", PropType.ContentId);
            Add("ImageColor3", PropType.Color3);
            Add("ImageRectOffset", PropType.Vector2);
            Add("ImageRectSize", PropType.Vector2);
            Add("ImageTransparency", PropType.Float);
            Add("ResampleMode", PropType.Enum, "ResampleMode");
            Add("ScaleType", PropType.Enum, "ScaleType");
            // SliceCenter (Rect2D) omitted: the 0.712 client reads type 38 with a different layout and drops the packet.
            Add("SliceScale", PropType.Float);
            Add("TileSize", PropType.UDim2);
        }
    }

    void BuildAll()
    {
        // --- Core Services (sent in 0x81) ---
        AddClass("Workspace", c =>
        {
            c.Add("AllowThirdPartySales", PropType.Bool);
            c.Add("ClientAnimatorThrottling", PropType.Enum, "ClientAnimatorThrottlingMode");
            c.Add("DistributedGameTime", PropType.Double);
            c.Add("FallenPartsDestroyHeight", PropType.Float);
            c.Add("Gravity", PropType.Float);
            c.Add("StreamingEnabled", PropType.Bool);
            c.Add("PrimaryPart", PropType.Ref);
        });
        AddClass("Players", c =>
        {
            c.Add("CharacterAutoLoads", PropType.Bool);
            c.Add("MaxPlayersInternal", PropType.Int);
            c.Add("PreferredPlayersInternal", PropType.Int);
            c.Add("RespawnTime", PropType.Float);
        });
        AddClass("Lighting", c =>
        {
            c.Add("Ambient", PropType.Color3);
            c.Add("Brightness", PropType.Float);
            c.Add("ClockTime", PropType.Float);
            c.Add("ColorShift_Bottom", PropType.Color3);
            c.Add("ColorShift_Top", PropType.Color3);
            c.Add("EnvironmentDiffuseScale", PropType.Float);
            c.Add("EnvironmentSpecularScale", PropType.Float);
            c.Add("ExposureCompensation", PropType.Float);
            c.Add("FogColor", PropType.Color3);
            c.Add("FogEnd", PropType.Float);
            c.Add("FogStart", PropType.Float);
            c.Add("GeographicLatitude", PropType.Float);
            c.Add("GlobalShadows", PropType.Bool);
            c.Add("OutdoorAmbient", PropType.Color3);
            c.Add("Outlines", PropType.Bool);
            c.Add("ShadowSoftness", PropType.Float);
            c.Add("Technology", PropType.Enum, "Technology");
            c.Add("TimeOfDay", PropType.String);
        });
        AddClass("StarterGui");
        AddClass("StarterPack");
        AddClass("StarterPlayer", c =>
        {
            c.Add("AutoJumpEnabled", PropType.Bool);
            c.Add("CameraMaxZoomDistance", PropType.Float);
            c.Add("CameraMinZoomDistance", PropType.Float);
            c.Add("CharacterJumpPower", PropType.Float);
            c.Add("CharacterUseJumpPower", PropType.Bool);
            c.Add("CharacterWalkSpeed", PropType.Float);
            c.Add("EnableMouseLockOption", PropType.Bool);
            c.Add("HealthDisplayDistance", PropType.Float);
            c.Add("LoadCharacterAppearance", PropType.Bool);
            c.Add("NameDisplayDistance", PropType.Float);
        });
        AddClass("StarterPlayerScripts");
        AddClass("StarterCharacterScripts");
        AddClass("ReplicatedFirst");
        AddClass("ReplicatedStorage");
        AddClass("RobloxReplicatedStorage");
        AddClass("SoundService");
        AddClass("MaterialService");
        AddClass("Teams");
        AddClass("JointsService");
        AddClass("Chat", c =>
        {
            c.Add("BubbleChatEnabled", PropType.Bool);
            c.Add("IsAutoMigrated", PropType.Bool);
            c.Add("LoadDefaultChat", PropType.Bool);
            c.AddEvent("ReconcileCommunicationAccessCompleted", (PropType.String, null));
            c.AddEvent("ReconcileCommunicationAccessSignal");
        });
        AddClass("TextChatService", c =>
        {
            c.Add("ChatVersion", PropType.Enum, "ChatVersion");
            c.Add("CreateDefaultCommands", PropType.Bool);
            c.Add("CreateDefaultTextChannels", PropType.Bool);
            c.Add("IsLegacyChatDisabled", PropType.Bool);
            c.AddEvent("ClientToServerMessageReplicateSignalV2",
                (PropType.String, null), (PropType.String, null), (PropType.String, null),
                (PropType.Ref, null), (PropType.Ref, null));
            c.AddEvent("ClientToServerMessageReplicateSignalV3",
                (PropType.String, null), (PropType.String, null), (PropType.String, null),
                (PropType.Ref, null), (PropType.Ref, null), (PropType.Bool, null), (PropType.Bool, null));
            c.AddEvent("ServerToClientMessageReplicateSignal",
                (PropType.String, null), (PropType.String, null), (PropType.String, null), (PropType.String, null),
                (PropType.Ref, null), (PropType.Ref, null), (PropType.DateTime, null), (PropType.Enum, "TextChatMessageStatus"));
        });
        AddClass("TextChannel");
        AddClass("TextSource", c =>
        {
            c.Add("CanSend", PropType.Bool);
            c.Add("UserIdReplicated", PropType.Int64);
        });
        AddClass("TextChatCommand", c =>
        {
            c.Add("AutocompleteVisible", PropType.Bool);
            c.Add("Enabled", PropType.Bool);
            c.Add("PrimaryAlias", PropType.String);
            c.Add("SecondaryAlias", PropType.String);
        });
        AddClass("ChatWindowConfiguration", c =>
        {
            c.Add("BackgroundColor3", PropType.Color3);
            c.Add("BackgroundTransparency", PropType.Double);
            c.Add("Enabled", PropType.Bool);
            c.Add("HeightScale", PropType.Float);
            c.Add("HorizontalAlignment", PropType.Enum, "HorizontalAlignment");
            c.Add("TextColor3", PropType.Color3);
            c.Add("TextSize", PropType.Int64);
            c.Add("VerticalAlignment", PropType.Enum, "VerticalAlignment");
            c.Add("WidthScale", PropType.Float);
        });
        AddClass("ChatInputBarConfiguration", c =>
        {
            c.Add("AutocompleteEnabled", PropType.Bool);
            c.Add("BackgroundColor3", PropType.Color3);
            c.Add("BackgroundTransparency", PropType.Double);
            c.Add("Enabled", PropType.Bool);
            c.Add("KeyboardKeyCode", PropType.Enum, "KeyCode");
            c.Add("TargetTextChannel", PropType.Ref);
            c.Add("TextColor3", PropType.Color3);
            c.Add("TextSize", PropType.Int64);
        });
        AddClass("BubbleChatConfiguration", c =>
        {
            c.Add("BackgroundColor3", PropType.Color3);
            c.Add("BackgroundTransparency", PropType.Double);
            c.Add("BubbleDuration", PropType.Float);
            c.Add("Enabled", PropType.Bool);
            c.Add("TextColor3", PropType.Color3);
            c.Add("TextSize", PropType.Int64);
        });
        AddClass("RemoteFunction", c =>
        {
            c.AddEvent("RemoteOnInvokeClient", (PropType.Int, null), (PropType.Tuple, null));
            c.AddEvent("RemoteOnInvokeError", (PropType.Int, null), (PropType.String, null));
            c.AddEvent("RemoteOnInvokeServer", (PropType.Int, null), (PropType.Ref, null), (PropType.Tuple, null));
            c.AddEvent("RemoteOnInvokeSuccess", (PropType.Int, null), (PropType.Tuple, null));
        });
        AddClass("RemoteEvent", c =>
        {
            c.AddEvent("OnClientEvent", (PropType.Tuple, null));
            c.AddEvent("OnRemoteServerEvent", (PropType.Tuple, null));
            c.AddEvent("OnServerEvent", (PropType.Ref, null), (PropType.Tuple, null));
        });
        AddClass("UnreliableRemoteEvent", c =>
        {
            c.AddEvent("OnClientEvent", (PropType.Tuple, null));
            c.AddEvent("OnServerEvent", (PropType.Ref, null), (PropType.Tuple, null));
        });
        AddClass("StringValue", c => c.Add("Value", PropType.String));
        AddClass("PlayerScripts");
        AddClass("LocalScript", c =>
        {
            c.Add("Source", PropType.ProtectedStringBytecode);
            c.Add("Disabled", PropType.Bool);
            c.Add("LinkedSource", PropType.ContentId);
            c.Add("RunContext", PropType.Enum, "RunContext");
            c.Add("ScriptGuid", PropType.String);
            c.Add("isPlayerScript", PropType.Bool);
        });
        AddClass("ModuleScript", c =>
        {
            c.Add("LinkedSource", PropType.ContentId);
            c.Add("Source", PropType.ProtectedStringBytecode);
            c.Add("ScriptGuid", PropType.String);
            c.Add("isPlayerScript", PropType.Bool);
        });
        AddClass("InsertService");
        AddClass("LocalizationService");
        AddClass("MarketplaceService");
        // server -> clients when a badge is awarded; the CoreGui shows the message (BadgeService.c, 0.735)
        AddClass("BadgeService", c => c.AddEvent("BadgeAwarded", (PropType.String, null), (PropType.Int64, null), (PropType.Int64, null)));
        AddClass("LogService");
        AddClass("PolicyService");
        AddClass("ProximityPromptService");
        AddClass("TeleportService");
        AddClass("TestService");
        AddClass("VRService");
        AddClass("SocialService");
        AddClass("FriendService");
        AddClass("AvatarSettings");
        AddClass("CSGDictionaryService");
        AddClass("PlayerHydrationService");
        // Native voice (Voice.cs): the server-set switches and the 0.712 signalling events.
        AddClass("VoiceChatService", c =>
        {
            foreach (var p in Voice.EnableProperties) c.Add(p, PropType.Bool);
            foreach (var e in Voice.Events) c.AddEvent(e.Name, e.Args.Select(Voice.SchemaType).ToArray());
        });
        AddClass("AvatarChatService", c =>
        {
            c.AddEvent("OnClientFeatures", (PropType.Int, null));
        });
        AddClass("CaptureService");
        AddClass("SafetyService");
        AddClass("ExperienceAuthService");
        AddClass("FeatureRestrictionManager");
        AddClass("AssetService");

        // --- Player & Player Containers ---
        AddClass("Player", c =>
        {
            c.Add("AccountAgeReplicate", PropType.Int);
            c.Add("AutoJumpEnabled", PropType.Bool);
            c.Add("CameraMaxZoomDistance", PropType.Float);
            c.Add("CameraMinZoomDistance", PropType.Float);
            c.Add("CameraMode", PropType.Enum, "CameraMode");
            c.Add("CanLoadCharacterAppearance", PropType.Bool);
            c.Add("Character", PropType.Ref);
            c.Add("CharacterAppearance", PropType.String);
            c.Add("CharacterAppearanceId", PropType.Int64);
            c.Add("ChararacterRegionId", PropType.Vector3);
            c.Add("ChatPrivacyMode", PropType.Enum, "ChatPrivacyMode");
            c.Add("DevEnableMouseLock", PropType.Bool);
            c.Add("DisplayName", PropType.String);
            c.Add("HasVerifiedBadge", PropType.Bool);
            c.Add("HealthDisplayDistance", PropType.Float);
            c.Add("InternalCharacterAppearanceLoaded", PropType.Bool);
            c.Add("MaxSimulationRadius", PropType.Float);
            c.Add("MembershipTypeReplicate", PropType.Enum, "MembershipType");
            c.Add("NameDisplayDistance", PropType.Float);
            c.Add("Neutral", PropType.Bool);
            c.Add("ReplicationFocus", PropType.Ref);
            c.Add("RespawnLocation", PropType.Ref);
            c.Add("SimulationRadius", PropType.Float);
            c.Add("SuperSafeChatReplicate", PropType.Bool);
            c.Add("UserId", PropType.Int64);
            c.Add("userId", PropType.Int64);
        });
        AddClass("PlayerGui");
        AddClass("Backpack");
        AddClass("StarterGear");

        // --- World Geometry & Instances ---
        AddClass("Model", c =>
        {
            c.Add("PrimaryPart", PropType.Ref);
            c.Add("ScaleFactor", PropType.Float);
        });
        AddClass("Folder");
        AddClass("Part", c =>
        {
            c.Add("shape", PropType.Enum, "PartType");
            c.Add("formFactorRaw", PropType.Enum, "FormFactor");
            c.AddBasePartProps();
        });
        AddClass("WedgePart", c => c.AddBasePartProps());
        AddClass("CornerWedgePart", c => c.AddBasePartProps());
        AddClass("TrussPart", c => c.AddBasePartProps());
        AddClass("Seat", c =>
        {
            c.Add("Disabled", PropType.Bool);
            c.AddBasePartProps();
            // the sitting player's client asks for the weld (Seat::createSeatWeld in 0.735) and drops it on jump
            c.AddEvent("RemoteCreateSeatWeld", (PropType.Ref, null));
            c.AddEvent("RemoteDestroySeatWeld");
        });
        AddClass("SpawnLocation", c =>
        {
            c.Add("AllowTeamChangeOnTouch", PropType.Bool);
            c.Add("Duration", PropType.Int);
            c.Add("Enabled", PropType.Bool);
            c.Add("Neutral", PropType.Bool);
            c.Add("shape", PropType.Enum, "PartType");
            c.Add("formFactorRaw", PropType.Enum, "FormFactor");
            c.AddBasePartProps();
        });
        AddClass("MeshPart", c =>
        {
            c.Add("DoubleSided", PropType.Bool);
            c.Add("InitialSize", PropType.Vector3);
            c.Add("MeshId", PropType.ContentId);
            c.Add("RenderFidelity", PropType.Enum, "RenderFidelity");
            c.Add("TextureID", PropType.ContentId);
            c.AddBasePartProps();
        });
        AddClass("Terrain", c => c.AddBasePartProps());

        // --- Visuals, Meshes, Joints, Character ---
        AddClass("Humanoid", c =>
        {
            c.Add("AutoJumpEnabled", PropType.Bool);
            c.Add("AutoRotate", PropType.Bool);
            c.Add("BreakJointsOnDeath", PropType.Bool);
            c.Add("CameraOffset", PropType.Vector3);
            c.Add("DisplayDistanceType", PropType.Enum, "HumanoidDisplayDistanceType");
            c.Add("DisplayName", PropType.String);
            c.Add("EvaluateStateMachine", PropType.Bool);
            c.Add("HealthDisplayDistance", PropType.Float);
            c.Add("HealthDisplayType", PropType.Enum, "HumanoidHealthDisplayType");
            c.Add("Health_XML", PropType.Float);
            c.Add("HipHeight", PropType.Float);
            c.Add("JumpHeight", PropType.Float);
            c.Add("JumpPower", PropType.Float);
            c.Add("MaxHealth", PropType.Float);
            c.Add("MaxSlopeAngle", PropType.Float);
            c.Add("NameDisplayDistance", PropType.Float);
            c.Add("NetworkHumanoidState", PropType.Enum, "HumanoidStateType");
            c.Add("PlatformStand", PropType.Bool);
            c.Add("RequiresNeck", PropType.Bool);
            c.Add("RigType", PropType.Enum, "HumanoidRigType");
            c.Add("Sit", PropType.Bool);
            c.Add("UseJumpPower", PropType.Bool);
            c.Add("WalkSpeed", PropType.Float);
            // client -> server requests from the character's owner (Humanoid::breakJoints, fireServerResetCharacter, equipTool)
            c.AddEvent("ServerBreakJoints");
            c.AddEvent("ServerEquipTool", (PropType.Ref, null));
            c.AddEvent("ServerResetCharacter");
        });
        // Animation replication: the owner of a character fires this on its Animator for every track change and the
        // server passes it on. Signature read from the 0.712 player's RTTI (RemoteEventDesc<Animator, void(ContentId,
        // bool, float, float, float, float, AnimationPriority, bool, int)>), the same as replicateAnimationUpdate in 0.735.
        AddClass("Animator", c => c.AddEvent("OnCombinedUpdate",
            (PropType.ContentId, null), (PropType.Bool, null),
            (PropType.Float, null), (PropType.Float, null), (PropType.Float, null), (PropType.Float, null),
            (PropType.Enum, "AnimationPriority"), (PropType.Bool, null), (PropType.Int, null)));
        AddClass("Motor6D", c =>
        {
            c.Add("C0", PropType.CFrame);
            c.Add("C1", PropType.CFrame);
            c.Add("Enabled", PropType.Bool);
            c.Add("Part0", PropType.Ref);
            c.Add("Part1", PropType.Ref);
        });
        AddClass("Weld", c =>
        {
            c.Add("C0", PropType.CFrame);
            c.Add("C1", PropType.CFrame);
            c.Add("Enabled", PropType.Bool);
            c.Add("Part0", PropType.Ref);
            c.Add("Part1", PropType.Ref);
        });
        AddClass("Snap", c =>
        {
            c.Add("C0", PropType.CFrame);
            c.Add("C1", PropType.CFrame);
            c.Add("Enabled", PropType.Bool);
            c.Add("Part0", PropType.Ref);
            c.Add("Part1", PropType.Ref);
        });
        AddClass("Attachment", c =>
        {
            c.Add("CFrame", PropType.CFrame);
            c.Add("Visible", PropType.Bool);
        });
        AddClass("SpecialMesh", c =>
        {
            c.Add("MeshType", PropType.Enum, "MeshType");
            c.Add("MeshId", PropType.ContentId);
            c.Add("TextureId", PropType.ContentId);
            c.Add("Offset", PropType.Vector3);
            c.Add("Scale", PropType.Vector3);
            c.Add("VertexColor", PropType.Vector3);
        });
        AddClass("Decal", c =>
        {
            c.Add("Color3", PropType.Color3);
            c.Add("TextureContent", PropType.Content);
            c.Add("Transparency", PropType.Float);
            c.Add("Face", PropType.Enum, "NormalId");
        });
        AddClass("Texture", c =>
        {
            c.Add("OffsetStudsU", PropType.Float);
            c.Add("OffsetStudsV", PropType.Float);
            c.Add("StudsPerTileU", PropType.Float);
            c.Add("StudsPerTileV", PropType.Float);
            c.Add("Color3", PropType.Color3);
            c.Add("TextureContent", PropType.Content);
            c.Add("Transparency", PropType.Float);
            c.Add("Face", PropType.Enum, "NormalId");
        });
        AddClass("Sky", c =>
        {
            c.Add("CelestialBodiesShown", PropType.Bool);
            c.Add("MoonAngularSize", PropType.Float);
            c.Add("MoonTextureId", PropType.ContentId);
            c.Add("SkyboxBk", PropType.ContentId);
            c.Add("SkyboxDn", PropType.ContentId);
            c.Add("SkyboxFt", PropType.ContentId);
            c.Add("SkyboxLf", PropType.ContentId);
            c.Add("SkyboxRt", PropType.ContentId);
            c.Add("SkyboxUp", PropType.ContentId);
            c.Add("StarCount", PropType.Int);
            c.Add("SunAngularSize", PropType.Float);
            c.Add("SunTextureId", PropType.ContentId);
        });
        AddClass("Sound", c =>
        {
            c.Add("AudioContent", PropType.Content);
            c.Add("Looped", PropType.Bool);
            c.Add("Pitch", PropType.Float);
            c.Add("PlayingReplicator", PropType.Bool);
            c.Add("Volume", PropType.Float);
        });
        AddClass("PointLight", c =>
        {
            c.Add("Range", PropType.Float);
            c.Add("Brightness", PropType.Float);
            c.Add("Color", PropType.Color3);
            c.Add("Enabled", PropType.Bool);
            c.Add("Shadows", PropType.Bool);
        });
        AddClass("BodyColors", c =>
        {
            c.Add("HeadColor3", PropType.Color3);
            c.Add("LeftArmColor3", PropType.Color3);
            c.Add("LeftLegColor3", PropType.Color3);
            c.Add("RightArmColor3", PropType.Color3);
            c.Add("RightLegColor3", PropType.Color3);
            c.Add("TorsoColor3", PropType.Color3);
        });
        AddClass("Shirt", c => c.Add("ShirtTemplate", PropType.ContentId));
        AddClass("Pants", c => c.Add("PantsTemplate", PropType.ContentId));
        AddClass("Tool", c =>
        {
            c.Add("CanBeDropped", PropType.Bool);
            c.Add("Enabled", PropType.Bool);
            c.Add("Grip", PropType.CFrame);
            c.Add("RequiresHandle", PropType.Bool);
            c.Add("ToolTip", PropType.String);
            c.Add("TextureContent", PropType.Content);
        });
        AddClass("Camera");

        // --- Additional World, Mesh, Light, Atmosphere, Audio, Interaction, Value & GUI Classes ---
        AddClass("Configuration");
        AddClass("Team", c =>
        {
            c.Add("AutoAssignable", PropType.Bool);
            c.Add("TeamColor", PropType.BrickColor);
        });
        AddClass("BlockMesh", c =>
        {
            c.Add("Offset", PropType.Vector3);
            c.Add("Scale", PropType.Vector3);
            c.Add("VertexColor", PropType.Vector3);
        });
        AddClass("CylinderMesh", c =>
        {
            c.Add("Offset", PropType.Vector3);
            c.Add("Scale", PropType.Vector3);
            c.Add("VertexColor", PropType.Vector3);
        });
        AddClass("SurfaceAppearance", c =>
        {
            c.Add("AlphaMode", PropType.Enum, "AlphaMode");
            c.Add("Color", PropType.Color3);
            c.Add("ColorMap", PropType.ContentId);
            c.Add("MetalnessMap", PropType.ContentId);
            c.Add("NormalMap", PropType.ContentId);
            c.Add("RoughnessMap", PropType.ContentId);
        });
        AddClass("SpotLight", c =>
        {
            c.Add("Angle", PropType.Float);
            c.Add("Brightness", PropType.Float);
            c.Add("Color", PropType.Color3);
            c.Add("Enabled", PropType.Bool);
            c.Add("Face", PropType.Enum, "NormalId");
            c.Add("Range", PropType.Float);
            c.Add("Shadows", PropType.Bool);
        });
        AddClass("SurfaceLight", c =>
        {
            c.Add("Angle", PropType.Float);
            c.Add("Brightness", PropType.Float);
            c.Add("Color", PropType.Color3);
            c.Add("Enabled", PropType.Bool);
            c.Add("Face", PropType.Enum, "NormalId");
            c.Add("Range", PropType.Float);
            c.Add("Shadows", PropType.Bool);
        });
        AddClass("Atmosphere", c =>
        {
            c.Add("Color", PropType.Color3);
            c.Add("Decay", PropType.Color3);
            c.Add("Density", PropType.Float);
            c.Add("Glare", PropType.Float);
            c.Add("Haze", PropType.Float);
            c.Add("Offset", PropType.Float);
        });
        AddClass("Clouds", c =>
        {
            c.Add("Color", PropType.Color3);
            c.Add("Cover", PropType.Float);
            c.Add("Density", PropType.Float);
            c.Add("Enabled", PropType.Bool);
        });
        AddClass("BloomEffect", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("Intensity", PropType.Float);
            c.Add("Size", PropType.Float);
            c.Add("Threshold", PropType.Float);
        });
        AddClass("BlurEffect", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("Size", PropType.Float);
        });
        AddClass("ColorCorrectionEffect", c =>
        {
            c.Add("Brightness", PropType.Float);
            c.Add("Contrast", PropType.Float);
            c.Add("Enabled", PropType.Bool);
            c.Add("Saturation", PropType.Float);
            c.Add("TintColor", PropType.Color3);
        });
        AddClass("SunRaysEffect", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("Intensity", PropType.Float);
            c.Add("Spread", PropType.Float);
        });
        AddClass("DepthOfFieldEffect", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("FarIntensity", PropType.Float);
            c.Add("FocusDistance", PropType.Float);
            c.Add("InFocusRadius", PropType.Float);
            c.Add("NearIntensity", PropType.Float);
        });
        AddClass("ParticleEmitter", c =>
        {
            c.Add("Drag", PropType.Float);
            c.Add("EmissionDirection", PropType.Enum, "NormalId");
            c.Add("Enabled", PropType.Bool);
            c.Add("Lifetime", PropType.NumberRange);
            c.Add("LightEmission", PropType.Float);
            c.Add("LightInfluence", PropType.Float);
            c.Add("LockedToPart", PropType.Bool);
            c.Add("Rate", PropType.Float);
            c.Add("RotSpeed", PropType.NumberRange);
            c.Add("Rotation", PropType.NumberRange);
            c.Add("Speed", PropType.NumberRange);
            c.Add("SpreadAngle", PropType.Vector2);
            c.Add("Texture", PropType.ContentId);
            c.Add("TimeScale", PropType.Float);
            c.Add("VelocityInheritance", PropType.Float);
            c.Add("ZOffset", PropType.Float);
        });
        AddClass("Beam", c =>
        {
            c.Add("Attachment0", PropType.Ref);
            c.Add("Attachment1", PropType.Ref);
            c.Add("CurveSize0", PropType.Float);
            c.Add("CurveSize1", PropType.Float);
            c.Add("Enabled", PropType.Bool);
            c.Add("FaceCamera", PropType.Bool);
            c.Add("LightEmission", PropType.Float);
            c.Add("LightInfluence", PropType.Float);
            c.Add("Segments", PropType.Int);
            c.Add("Texture", PropType.ContentId);
            c.Add("TextureLength", PropType.Float);
            c.Add("TextureSpeed", PropType.Float);
            c.Add("Width0", PropType.Float);
            c.Add("Width1", PropType.Float);
            c.Add("ZOffset", PropType.Float);
        });
        AddClass("Trail", c =>
        {
            c.Add("Attachment0", PropType.Ref);
            c.Add("Attachment1", PropType.Ref);
            c.Add("Enabled", PropType.Bool);
            c.Add("FaceCamera", PropType.Bool);
            c.Add("Lifetime", PropType.Float);
            c.Add("LightEmission", PropType.Float);
            c.Add("LightInfluence", PropType.Float);
            c.Add("MaxLength", PropType.Float);
            c.Add("MinLength", PropType.Float);
            c.Add("Texture", PropType.ContentId);
            c.Add("TextureLength", PropType.Float);
        });
        AddClass("Fire", c =>
        {
            c.Add("Color", PropType.Color3);
            c.Add("Enabled", PropType.Bool);
            c.Add("Heat", PropType.Float);
            c.Add("SecondaryColor", PropType.Color3);
            c.Add("Size", PropType.Float);
        });
        AddClass("Smoke", c =>
        {
            c.Add("Color", PropType.Color3);
            c.Add("Enabled", PropType.Bool);
            c.Add("Opacity", PropType.Float);
            c.Add("RiseVelocity", PropType.Float);
            c.Add("Size", PropType.Float);
        });
        AddClass("Sparkles", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("SparkleColor", PropType.Color3);
        });
        AddClass("Highlight", c =>
        {
            c.Add("Adornee", PropType.Ref);
            c.Add("DepthMode", PropType.Enum, "HighlightDepthMode");
            c.Add("Enabled", PropType.Bool);
            c.Add("FillColor", PropType.Color3);
            c.Add("FillTransparency", PropType.Float);
            c.Add("OutlineColor", PropType.Color3);
            c.Add("OutlineTransparency", PropType.Float);
        });
        AddClass("SelectionBox", c =>
        {
            c.Add("Adornee", PropType.Ref);
            c.Add("Color3", PropType.Color3);
            c.Add("LineThickness", PropType.Float);
            c.Add("SurfaceColor3", PropType.Color3);
            c.Add("SurfaceTransparency", PropType.Float);
            c.Add("Transparency", PropType.Float);
            c.Add("Visible", PropType.Bool);
        });
        AddClass("Accessory", c =>
        {
            c.Add("AttachmentPoint", PropType.CFrame);
        });
        AddClass("CharacterMesh", c =>
        {
            c.Add("BaseTextureId", PropType.Int64);
            c.Add("BodyPart", PropType.Enum, "BodyPart");
            c.Add("MeshId", PropType.Int64);
            c.Add("OverlayTextureId", PropType.Int64);
        });
        AddClass("ShirtGraphic", c => c.Add("Graphic", PropType.ContentId));
        AddClass("HumanoidDescription");
        AddClass("WeldConstraint", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("Part0Internal", PropType.Ref);
            c.Add("Part1Internal", PropType.Ref);
        });
        AddClass("Motor", c =>
        {
            c.Add("C0", PropType.CFrame);
            c.Add("C1", PropType.CFrame);
            c.Add("Enabled", PropType.Bool);
            c.Add("Part0", PropType.Ref);
            c.Add("Part1", PropType.Ref);
        });
        AddClass("Glue", c =>
        {
            c.Add("C0", PropType.CFrame);
            c.Add("C1", PropType.CFrame);
            c.Add("Enabled", PropType.Bool);
            c.Add("Part0", PropType.Ref);
            c.Add("Part1", PropType.Ref);
        });
        AddClass("RopeConstraint", c =>
        {
            c.Add("Attachment0", PropType.Ref);
            c.Add("Attachment1", PropType.Ref);
            c.Add("Enabled", PropType.Bool);
            c.Add("Length", PropType.Float);
            c.Add("Thickness", PropType.Float);
            c.Add("Visible", PropType.Bool);
        });
        AddClass("RodConstraint", c =>
        {
            c.Add("Attachment0", PropType.Ref);
            c.Add("Attachment1", PropType.Ref);
            c.Add("Enabled", PropType.Bool);
            c.Add("Length", PropType.Float);
            c.Add("Thickness", PropType.Float);
            c.Add("Visible", PropType.Bool);
        });
        AddClass("BodyVelocity", c =>
        {
            c.Add("MaxForce", PropType.Vector3);
            c.Add("P", PropType.Float);
            c.Add("Velocity", PropType.Vector3);
        });
        AddClass("BodyPosition", c =>
        {
            c.Add("D", PropType.Float);
            c.Add("MaxForce", PropType.Vector3);
            c.Add("P", PropType.Float);
            c.Add("Position", PropType.Vector3);
        });
        AddClass("BodyGyro", c =>
        {
            c.Add("CFrame", PropType.CFrame);
            c.Add("D", PropType.Float);
            c.Add("MaxTorque", PropType.Vector3);
            c.Add("P", PropType.Float);
        });
        AddClass("BodyForce", c => c.Add("Force", PropType.Vector3));
        AddClass("SoundGroup", c => c.Add("Volume", PropType.Float));
        AddClass("ReverbSoundEffect", c =>
        {
            c.Add("DecayTime", PropType.Float);
            c.Add("Density", PropType.Float);
            c.Add("Diffusion", PropType.Float);
            c.Add("DryLevel", PropType.Float);
            c.Add("Enabled", PropType.Bool);
            c.Add("WetLevel", PropType.Float);
        });
        AddClass("DistortionSoundEffect", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("Level", PropType.Float);
            c.Add("Priority", PropType.Int);
        });
        AddClass("PitchShiftSoundEffect", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("Octave", PropType.Float);
            c.Add("Priority", PropType.Int);
        });
        AddClass("AnimationController");
        AddClass("Bone", c =>
        {
            c.Add("CFrame", PropType.CFrame);
            c.Add("Visible", PropType.Bool);
        });
        AddClass("ConeHandleAdornment", c =>
        {
            c.Add("Adornee", PropType.Ref);
            c.Add("AlwaysOnTop", PropType.Bool);
            c.Add("CFrame", PropType.CFrame);
            c.Add("Color3", PropType.Color3);
            c.Add("Height", PropType.Float);
            c.Add("Radius", PropType.Float);
            c.Add("SizeRelativeOffset", PropType.Vector3);
            c.Add("Transparency", PropType.Float);
            c.Add("Visible", PropType.Bool);
            c.Add("ZIndex", PropType.Int);
        });
        AddClass("EqualizerSoundEffect", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("HighGain", PropType.Float);
            c.Add("LowGain", PropType.Float);
            c.Add("MidGain", PropType.Float);
        });
        AddClass("HopperBin", c =>
        {
            c.Add("Active", PropType.Bool);
            c.Add("BinType", PropType.Enum, "BinType");
            c.Add("TextureId", PropType.ContentId);
        });
        AddClass("ClickDetector", c =>
        {
            c.Add("CursorIcon", PropType.ContentId);
            c.Add("MaxActivationDistance", PropType.Float);
            // client -> server click/hover (0 click, 1 hover enter, 2 hover leave, 3 right click), as in 0.735 mouseActionReplicate
            c.AddEvent("MouseActionReplicated", (PropType.Ref, null), (PropType.Int, null));
        });
        AddClass("ProximityPrompt", c =>
        {
            c.Add("ActionText", PropType.String);
            c.Add("AutoLocalize", PropType.Bool);
            c.Add("ClickablePrompt", PropType.Bool);
            c.Add("Enabled", PropType.Bool);
            c.Add("Exclusivity", PropType.Enum, "ProximityPromptExclusivity");
            c.Add("HoldDuration", PropType.Float);
            c.Add("KeyboardKeyCode", PropType.Enum, "KeyCode");
            c.Add("MaxActivationDistance", PropType.Float);
            c.Add("ObjectText", PropType.String);
            c.Add("RequiresLineOfSight", PropType.Bool);
            c.Add("Style", PropType.Enum, "ProximityPromptStyle");
            // client -> server (ProximityPrompt::trigger and friends fire these with the local player)
            c.AddEvent("ButtonHoldBeganActionReplicated", (PropType.Ref, null));
            c.AddEvent("ButtonHoldEndedActionReplicated", (PropType.Ref, null));
            c.AddEvent("TriggerEndedActionReplicated", (PropType.Ref, null));
            c.AddEvent("TriggeredActionReplicated", (PropType.Ref, null));
        });
        AddClass("BindableEvent");
        AddClass("BindableFunction");
        AddClass("Animation", c => c.Add("AnimationId", PropType.ContentId));
        AddClass("KeyframeSequence", c =>
        {
            c.Add("Loop", PropType.Bool);
            c.Add("Priority", PropType.Enum, "AnimationPriority");
        });
        AddClass("Keyframe", c => c.Add("Time", PropType.Float));
        AddClass("Pose", c =>
        {
            c.Add("CFrame", PropType.CFrame);
            c.Add("Weight", PropType.Float);
        });
        AddClass("IntValue", c => c.Add("Value", PropType.Int64));
        AddClass("NumberValue", c => c.Add("Value", PropType.Double));
        AddClass("BoolValue", c => c.Add("Value", PropType.Bool));
        AddClass("ObjectValue", c => c.Add("Value", PropType.Ref));
        AddClass("Color3Value", c => c.Add("Value", PropType.Color3));
        AddClass("Vector3Value", c => c.Add("Value", PropType.Vector3));
        AddClass("CFrameValue", c => c.Add("Value", PropType.CFrame));
        AddClass("BrickColorValue", c => c.Add("Value", PropType.BrickColor));

        // --- GUI Classes ---
        AddClass("ScreenGui", c =>
        {
            c.Add("ClipToDeviceSafeArea", PropType.Bool);
            c.Add("DisplayOrder", PropType.Int);
            c.Add("Enabled", PropType.Bool);
            c.Add("ResetOnSpawn", PropType.Bool);
            c.Add("SafeAreaCompatibility", PropType.Enum, "SafeAreaCompatibility");
            c.Add("ScreenInsets", PropType.Enum, "ScreenInsets");
            c.Add("ZIndexBehavior", PropType.Enum, "ZIndexBehavior");
        });
        AddClass("BillboardGui", c =>
        {
            c.Add("Active", PropType.Bool);
            c.Add("Adornee", PropType.Ref);
            c.Add("AlwaysOnTop", PropType.Bool);
            c.Add("ClipsDescendants", PropType.Bool);
            c.Add("Enabled", PropType.Bool);
            c.Add("ExtentsOffset", PropType.Vector3);
            c.Add("ExtentsOffsetWorldSpace", PropType.Vector3);
            c.Add("LightInfluence", PropType.Float);
            c.Add("MaxDistance", PropType.Float);
            c.Add("ResetOnSpawn", PropType.Bool);
            c.Add("Size", PropType.UDim2);
            c.Add("SizeOffset", PropType.Vector2);
            c.Add("StudsOffset", PropType.Vector3);
            c.Add("StudsOffsetWorldSpace", PropType.Vector3);
            c.Add("ZIndexBehavior", PropType.Enum, "ZIndexBehavior");
        });
        AddClass("SurfaceGui", c =>
        {
            c.Add("Active", PropType.Bool);
            c.Add("Adornee", PropType.Ref);
            c.Add("AlwaysOnTop", PropType.Bool);
            c.Add("CanvasSize", PropType.Vector2);
            c.Add("ClipsDescendants", PropType.Bool);
            c.Add("Enabled", PropType.Bool);
            c.Add("Face", PropType.Enum, "NormalId");
            c.Add("LightInfluence", PropType.Float);
            c.Add("PixelsPerStud", PropType.Float);
            c.Add("ResetOnSpawn", PropType.Bool);
            c.Add("ZIndexBehavior", PropType.Enum, "ZIndexBehavior");
        });
        AddClass("Frame", c => c.AddGuiObjectProps());
        AddClass("ScrollingFrame", c =>
        {
            c.AddGuiObjectProps();
            c.Add("AutomaticCanvasSize", PropType.Enum, "AutomaticSize");
            c.Add("CanvasPosition", PropType.Vector2);
            c.Add("CanvasSize", PropType.UDim2);
            c.Add("ElasticBehavior", PropType.Enum, "ElasticBehavior");
            c.Add("ScrollBarImageColor3", PropType.Color3);
            c.Add("ScrollBarImageTransparency", PropType.Float);
            c.Add("ScrollBarThickness", PropType.Int);
            c.Add("ScrollingDirection", PropType.Enum, "ScrollingDirection");
            c.Add("ScrollingEnabled", PropType.Bool);
        });
        AddClass("ViewportFrame", c =>
        {
            c.AddGuiObjectProps();
            c.Add("Ambient", PropType.Color3);
            c.Add("ImageColor3", PropType.Color3);
            c.Add("ImageTransparency", PropType.Float);
            c.Add("LightColor", PropType.Color3);
            c.Add("LightDirection", PropType.Vector3);
        });
        AddClass("TextLabel", c =>
        {
            c.AddGuiObjectProps();
            c.AddTextProps();
        });
        AddClass("TextButton", c =>
        {
            c.AddGuiObjectProps();
            c.AddTextProps();
            c.Add("AutoButtonColor", PropType.Bool);
            c.Add("Modal", PropType.Bool);
            c.Add("Selected", PropType.Bool);
        });
        AddClass("TextBox", c =>
        {
            c.AddGuiObjectProps();
            c.AddTextProps();
            c.Add("ClearTextOnFocus", PropType.Bool);
            c.Add("MultiLine", PropType.Bool);
            c.Add("PlaceholderColor3", PropType.Color3);
            c.Add("PlaceholderText", PropType.String);
            c.Add("TextEditable", PropType.Bool);
        });
        AddClass("ImageLabel", c =>
        {
            c.AddGuiObjectProps();
            c.AddImageProps();
        });
        AddClass("ImageButton", c =>
        {
            c.AddGuiObjectProps();
            c.AddImageProps();
            c.Add("AutoButtonColor", PropType.Bool);
            c.Add("Modal", PropType.Bool);
            c.Add("Selected", PropType.Bool);
        });
        AddClass("UICorner", c => c.Add("CornerRadius", PropType.UDim));
        AddClass("UIStroke", c =>
        {
            c.Add("ApplyStrokeMode", PropType.Enum, "ApplyStrokeMode");
            c.Add("Color", PropType.Color3);
            c.Add("Enabled", PropType.Bool);
            c.Add("LineJoinMode", PropType.Enum, "LineJoinMode");
            c.Add("Thickness", PropType.Float);
            c.Add("Transparency", PropType.Float);
        });
        AddClass("UIGradient", c =>
        {
            c.Add("Enabled", PropType.Bool);
            c.Add("Offset", PropType.Vector2);
            c.Add("Rotation", PropType.Float);
        });
        AddClass("UIListLayout", c =>
        {
            c.Add("FillDirection", PropType.Enum, "FillDirection");
            c.Add("HorizontalAlignment", PropType.Enum, "HorizontalAlignment");
            c.Add("Padding", PropType.UDim);
            c.Add("SortOrder", PropType.Enum, "SortOrder");
            c.Add("VerticalAlignment", PropType.Enum, "VerticalAlignment");
            c.Add("Wraps", PropType.Bool);
        });
        AddClass("UIGridLayout", c =>
        {
            c.Add("CellPadding", PropType.UDim2);
            c.Add("CellSize", PropType.UDim2);
            c.Add("FillDirection", PropType.Enum, "FillDirection");
            c.Add("FillDirectionMaxCells", PropType.Int);
            c.Add("HorizontalAlignment", PropType.Enum, "HorizontalAlignment");
            c.Add("SortOrder", PropType.Enum, "SortOrder");
            c.Add("StartCorner", PropType.Enum, "StartCorner");
            c.Add("VerticalAlignment", PropType.Enum, "VerticalAlignment");
        });
        AddClass("UIPadding", c =>
        {
            c.Add("PaddingBottom", PropType.UDim);
            c.Add("PaddingLeft", PropType.UDim);
            c.Add("PaddingRight", PropType.UDim);
            c.Add("PaddingTop", PropType.UDim);
        });
        AddClass("UIAspectRatioConstraint", c =>
        {
            c.Add("AspectRatio", PropType.Float);
            c.Add("AspectType", PropType.Enum, "AspectType");
            c.Add("DominantAxis", PropType.Enum, "DominantAxis");
        });
        AddClass("UIScale", c => c.Add("Scale", PropType.Float));
        AddClass("UISizeConstraint", c =>
        {
            c.Add("MaxSize", PropType.Vector2);
            c.Add("MinSize", PropType.Vector2);
        });
        AddClass("CanvasGroup", c =>
        {
            c.AddGuiObjectProps();
            c.Add("GroupColor3", PropType.Color3);
            c.Add("GroupTransparency", PropType.Float);
        });
        AddClass("UITextSizeConstraint", c =>
        {
            c.Add("MaxTextSize", PropType.Int);
            c.Add("MinTextSize", PropType.Int);
        });
        AddClass("BallSocketConstraint", c =>
        {
            c.Add("Attachment0", PropType.Ref);
            c.Add("Attachment1", PropType.Ref);
            c.Add("Enabled", PropType.Bool);
            c.Add("LimitsEnabled", PropType.Bool);
            c.Add("UpperAngle", PropType.Float);
            c.Add("TwistLimitsEnabled", PropType.Bool);
            c.Add("TwistLowerAngle", PropType.Float);
            c.Add("TwistUpperAngle", PropType.Float);
            c.Add("Restitution", PropType.Float);
            c.Add("Visible", PropType.Bool);
        });
        AddClass("HingeConstraint", c =>
        {
            c.Add("Attachment0", PropType.Ref);
            c.Add("Attachment1", PropType.Ref);
            c.Add("Enabled", PropType.Bool);
            c.Add("LimitsEnabled", PropType.Bool);
            c.Add("UpperAngle", PropType.Float);
            c.Add("LowerAngle", PropType.Float);
            c.Add("Restitution", PropType.Float);
            c.Add("Visible", PropType.Bool);
        });
    }

    /// <summary>References the 0.712 player cannot be given inside a new instance or a property update (an
    /// ObjectValue's Value ends the session with error 260), and constraint ends: the state bridge sets these.</summary>
    public static bool RefByBridge(string className, byte type) =>
        type == PropType.Ref && className is "ObjectValue" or "BallSocketConstraint" or "HingeConstraint" or "RopeConstraint" or "RodConstraint";

    byte[] SerializePacket97()
    {
        var raw = new NetWriter(8192);
        raw.WriteU8(3); // Schema version 3
        raw.WriteU64LE(0); // 8 zero header bytes

        // Enums
        raw.WriteVarInt((ulong)_enums.Count);
        foreach (var e in _enums)
        {
            raw.WriteString(e);
            raw.WriteU8(7);
        }

        // Classes, Props, Events counts
        raw.WriteVarInt((ulong)_classes.Count);
        raw.WriteVarInt((ulong)_totalProps);
        raw.WriteVarInt((ulong)_totalEvents);

        foreach (var cls in _classes)
        {
            raw.WriteString(cls.Name);
            raw.WriteVarInt((ulong)cls.Props.Count);
            foreach (var p in cls.Props)
            {
                raw.WriteString(p.Name);
                raw.WriteU8(p.Type);
                if (p.Type == PropType.Enum) raw.WriteU16LE(p.EnumId!.Value);
            }
            raw.WriteU16LE(cls.CFrameGlobalProp);
            raw.WriteVarInt((ulong)cls.Events.Count);
            foreach (var ev in cls.Events)
            {
                raw.WriteString(ev.Name);
                raw.WriteVarInt((ulong)ev.Args.Count);
                foreach (var arg in ev.Args)
                {
                    raw.WriteU8(arg.Type);
                    raw.WriteU16LE(arg.EnumId ?? 0xFFFF);
                }
            }
        }

        // Content prefix table (empty: we send full URIs)
        raw.WriteVarInt(0);
        // CachedName string dictionary (empty: we send literal lengths <= 127)
        raw.WriteVarInt(0);

        // Physics property groups (BaseParts with PhysicsRepRootPart + ReplicationPV)
        var physGroups = _classes.Where(c => c.PhysicsRepRootPartGlobalProp.HasValue && c.ReplicationPVGlobalProp.HasValue).ToList();
        raw.WriteU32LE((uint)physGroups.Count);
        foreach (var c in physGroups)
        {
            raw.WriteU32LE(c.Id);
            raw.WriteU32LE(2);
            raw.WriteU32LE(c.PhysicsRepRootPartGlobalProp!.Value);
            raw.WriteU32LE(c.ReplicationPVGlobalProp!.Value);
        }

        // Trailing codec versions (0 entries)
        raw.WriteVarInt(0);

        var pkt = new NetWriter(4096);
        pkt.WriteU8(0x97);
        pkt.WriteZstdBlock(raw.ToArray());
        return pkt.ToArray();
    }
}
