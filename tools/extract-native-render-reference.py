"""Read selected functions from the supplied symbol DB without running IDA/Ghidra.

Uses the already installed pyidbutil and Capstone. Outputs annotated assembly,
not guessed C, and rejects a database with mismatching reference symbols.
"""
import argparse
import json
from pathlib import Path
import sys
import struct

RANGES = (
    ("Geometry_FileMesh", 0x1050AD6B6, 0x1050AE41B, "addFileMesh"),
    ("Geometry_IsBigHead", 0x10517146B, 0x1051714C5, "isBigHead"),
    ("Camera_FocusingFrame", 0x104E0CE72, 0x104E0D0C4, "getFocusingFrame"),
    ("Scene_ShadowCamera", 0x105229D62, 0x105229EFE, "getShadowCamera"),
    ("LightGrid_BlurEncode", 0x105122BF0, 0x105122EFA, "lightingBlurAndEncode"),
    ("LightGrid_PointUnshadowed", 0x105120C2C, 0x105120E5A, "lightingUpdatePointLightSIMDILb0"),
    ("Lighting_ApplyColorShift", 0x1051E811F, 0x1051E81FE, "applyColorShift"),
    ("Geometry_MeshScale", 0x1050AD453, 0x1050AD6B6, "getMeshScale"),
    ("Geometry_GetExtra", 0x1050AE41B, 0x1050AE508, "getExtra"),
    ("Material_RoughnessAmplitude", 0x10516ED4E, 0x10516EDA6, "roughnessToAmplitude"),
    ("RenderCamera_Perspective4", 0x10447A414, 0x10447A592, "setProjectionPerspectiveEffff"),
    ("RenderCamera_Perspective6", 0x10447A592, 0x10447A778, "setProjectionPerspectiveEffffff"),
    ("LightingParameters_setTime", 0x103210916, 0x103210F28, "LightingParameters7setTime"),
    ("FastCluster_MaterialFlags", 0x10509ECB4, 0x10509EDEE, "createMaterialFlags"),
)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--symbols", type=Path, default=Path(r"C:\Users\Administrator\Downloads\RobloxStudioSymbols2026.i64"))
    parser.add_argument("--idb-library", type=Path, default=Path(r"C:\ryzon-local\pyidbutil"))
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    sys.path.insert(0, str(args.idb_library))
    import idblib
    from capstone import Cs, CS_ARCH_X86, CS_MODE_64, CS_OP_MEM, CS_OP_IMM
    from capstone.x86_const import X86_REG_RIP
    args.output.mkdir(parents=True, exist_ok=True)
    evidence = {"referenceBuild": "0.735 Mac Studio", "targetPurpose": "Rendering camera, lighting and material validation",
                "limitations": ["Addresses and assembly belong to the reference build, not the desktop binary.",
                                "This extracts assembly and symbols; it does not produce decompiled C."], "functions": []}
    with args.symbols.open("rb") as stream:
        database = idblib.IDBFile(stream)
        names = database.getsection(idblib.ID0File)
        image = database.getsection(idblib.ID1File)

        def read(address, size):
            if not image.find_segment(address) or image.segEnd(address) < address + size:
                raise ValueError("Reference range is not mapped in this database")
            return bytes(image.getFlags(ea) & 255 for ea in range(address, address + size))

        def string(address):
            if not image.find_segment(address):
                return None
            raw = read(address, min(160, image.segEnd(address) - address)).split(b"\0")[0]
            return raw.decode("ascii") if raw and all(32 <= byte < 127 for byte in raw) else None

        engine = Cs(CS_ARCH_X86, CS_MODE_64)
        engine.detail = True
        for label, start, end, expected in RANGES:
            symbol = names.name(start) or ""
            if expected not in symbol:
                raise ValueError(f"Symbol mismatch for {label}; use the matching supplied database")
            lines, strings = [], []
            for instruction in engine.disasm(read(start, end - start), start):
                annotations = []
                for operand in instruction.operands:
                    target = None
                    if operand.type == CS_OP_MEM and operand.mem.base == X86_REG_RIP:
                        target = instruction.address + instruction.size + operand.mem.disp
                    elif operand.type == CS_OP_IMM and instruction.mnemonic == "call":
                        target = operand.imm
                    if target is None:
                        continue
                    name = names.name(target)
                    if name:
                        annotations.append(name)
                    if operand.type == CS_OP_MEM and instruction.mnemonic in ("movss", "mulss", "divss", "addss", "subss", "movsd", "mulsd", "divsd"):
                        width = 8 if instruction.mnemonic.endswith("sd") else 4
                        try:
                            raw = read(target, width)
                            value = struct.unpack("<d" if width == 8 else "<f", raw)[0]
                            if abs(value) < 1e12 and (abs(value) > 1e-12 or value == 0):
                                annotations.append("constant=" + repr(value))
                        except (ValueError, OverflowError):
                            pass
                    if operand.type == CS_OP_MEM and instruction.mnemonic in ("mulps", "divps", "movaps", "addps", "subps", "minps", "maxps"):
                        try:
                            values = struct.unpack("<4f", read(target, 16))
                            if all(abs(value) < 1e6 and (value == 0 or abs(value) > 1e-12) for value in values):
                                annotations.append("vector=" + repr(values))
                        except (ValueError, OverflowError):
                            pass
                    if instruction.mnemonic == "lea":
                        value = string(target)
                        if value:
                            annotations.append(repr(value))
                            strings.append({"instruction": hex(instruction.address), "address": hex(target), "value": value})
                lines.append(f"{instruction.address:016x} {instruction.mnemonic:8} {instruction.op_str}" +
                             (" ; " + " | ".join(annotations) if annotations else ""))
            (args.output / (label + ".asm")).write_text("\n".join(lines) + "\n", encoding="utf-8")
            evidence["functions"].append({"label": label, "symbol": symbol, "start": hex(start),
                                          "end": hex(end), "instructions": len(lines), "strings": strings})
        tables = {}
        for label, address, fmt in (
            ("sunColorTimes", 0x1094D1F50, "10d"),
            ("ambientTimes", 0x1094D1FA0, "10d"),
            ("skyAmbientTimes", 0x1094D1FF0, "12d"),
            ("sunColorInit", 0x1094D1F00, "20f"),
        ):
            tables[label] = {"address": hex(address), "values": struct.unpack("<" + fmt, read(address, struct.calcsize("<" + fmt)))}
        (args.output / "lighting-tables.json").write_text(json.dumps(tables, indent=2) + "\n", encoding="utf-8")
    (args.output / "evidence.json").write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    print(f"Extracted {len(evidence['functions'])} bounded native reference ranges; no IDA/Ghidra runtime used.")


if __name__ == "__main__":
    main()
