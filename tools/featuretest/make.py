#!/usr/bin/env python3
"""Writes FeatureTest.rbxlx: a place whose scripts exercise server features and report PASS or FAIL.

Server checks print "[TEST server] ..." in the game server's log. Client checks run on the player's machine and
send their results to the server, which prints "[TEST client] ...". server.lua and client.lua are the checks.
"""
import pathlib
import sys
from xml.sax.saxutils import escape

HERE = pathlib.Path(__file__).parent
referent = 0


def prop(tag, name, value):
    return f'<{tag} name="{name}">{value}</{tag}>'


def frame(x, y, z):
    axes = "".join(f"<R{r}{c}>{1 if r == c else 0}</R{r}{c}>" for r in range(3) for c in range(3))
    return prop("CoordinateFrame", "CFrame", f"<X>{x}</X><Y>{y}</Y><Z>{z}</Z>{axes}")


def vector(name, x, y, z):
    return prop("Vector3", name, f"<X>{x}</X><Y>{y}</Y><Z>{z}</Z>")


def udim2(name, xs, xo, ys, yo):
    return prop("UDim2", name, f"<XS>{xs}</XS><XO>{xo}</XO><YS>{ys}</YS><YO>{yo}</YO>")


def item(cls, name, props="", children=()):
    global referent
    referent += 1
    return (f'<Item class="{cls}" referent="RBX{referent}"><Properties>{prop("string", "Name", escape(name))}{props}'
            f'</Properties>{"".join(children)}</Item>')


def part(name, x, y, z, color=0xFFA3A2A5, size=(4, 4, 4), children=(), cls="Part", anchored=True):
    return item(cls, name, frame(x, y, z) + vector("size", *size) + prop("bool", "Anchored", str(anchored).lower())
                + prop("Color3uint8", "Color3uint8", color) + prop("float", "Transparency", 0), children)


def script(cls, name, source, children=(), run_context=None):
    extra = prop("token", "RunContext", run_context) if run_context is not None else ""
    assert "]]>" not in source
    return item(cls, name, extra + prop("ProtectedString", "Source", f"<![CDATA[{source}]]>"), children)


def build(autorun=False):
    server = (HERE / "server.lua").read_text()
    client = (HERE / "client.lua").read_text()
    keeper = 'workspace:SetAttribute("RunContextClientRan", true)\n' \
             'script.Parent:SetAttribute("RunContextParent", true)\n'
    sign = item("SurfaceGui", "SignGui", prop("token", "Face", 5), [
        item("TextLabel", "Words", udim2("Size", 1, 0, 1, 0) + prop("string", "Text", "from the place file"))])
    workspace = item("Workspace", "Workspace", "", [
        part("Baseplate", 0, -2, 0, 0xFF4B974B, (256, 4, 256)),
        part("Spawn", 0, 1, 0, 0xFFF2F3F3, (8, 1, 8), cls="SpawnLocation"),
        part("MoveMe", 20, 4, 0, 0xFFC4281C),
        part("PaintMe", 26, 4, 0),
        part("RemoveMe", 32, 4, 0),
        part("TweenMe", 38, 4, 0),
        part("LightMe", 44, 4, 0),
        part("Sign", 50, 4, 0, size=(8, 6, 1), children=[sign]),
        part("ClickMe", -20, 4, 0, children=[item("ClickDetector", "ClickDetector")]),
        part("PromptMe", -26, 4, 0, children=[item("ProximityPrompt", "Prompt", prop("string", "ActionText", "Test"))]),
        part("Keeper", -32, 4, 0, children=[script("Script", "KeeperScript", keeper, run_context=2)]),
    ])
    storage = item("ReplicatedStorage", "ReplicatedStorage", "", [
        item("RemoteEvent", "TestLink"),
        item("RemoteEvent", "TestEcho"),
        item("RemoteEvent", "TestReport"),
        item("RemoteFunction", "TestFunction"),
        item("RemoteFunction", "TestAsk"),
        script("ModuleScript", "TestModule", "return { answer = 42 }\n"),
    ])
    server_storage = item("ServerStorage", "ServerStorage", "", ([item("BoolValue", "AutoRun")] if autorun else []) + [
        item("Model", "Template", "", [
            part("Body", 0, 12, 20, 0xFF0D69AC, children=[
                item("SpecialMesh", "Mesh", prop("token", "MeshType", 3)),
                item("SurfaceGui", "Gui", "", [item("TextLabel", "Label", prop("string", "Text", "cloned"))]),
            ]),
        ]),
    ])
    services = item("ServerScriptService", "ServerScriptService", "", [script("Script", "FeatureTestServer", server)])
    highlight = item("Highlight", "Highlight", prop("float", "FillTransparency", 0.5))
    attributes = ""
    player = item("StarterPlayer", "StarterPlayer", "", [
        item("StarterPlayerScripts", "StarterPlayerScripts", attributes, [
            script("LocalScript", "FeatureTestClient", client, [highlight]),
        ]),
    ])
    pack = item("StarterPack", "StarterPack", "", [
        item("Tool", "TestTool", "", [part("Handle", 0, 0, 0, size=(1, 1, 1), anchored=False)]),
    ])
    sounds = item("SoundService", "SoundService", "", [
        item("Sound", "TestSound", prop("Content", "SoundId", "<url>rbxassetid://12221967</url>")
             + prop("float", "Volume", 0.25)),
    ])
    roots = [workspace, item("Players", "Players"), item("Lighting", "Lighting"), storage, server_storage, services,
             player, pack, sounds, item("StarterGui", "StarterGui"), item("Teams", "Teams")]
    return '<roblox version="4">' + "".join(roots) + "</roblox>"


if __name__ == "__main__":
    autorun = "--autorun" in sys.argv
    paths = [a for a in sys.argv[1:] if a != "--autorun"]
    target = pathlib.Path(paths[0] if paths else HERE / "FeatureTest.rbxlx")
    target.write_text(build(autorun))
    print(target, target.stat().st_size, "bytes")
