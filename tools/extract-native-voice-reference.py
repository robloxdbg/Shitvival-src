"""Read selected functions from the supplied symbol DB without running IDA/Ghidra.

Uses the already installed pyidbutil and Capstone. Outputs annotated assembly,
not guessed C, and rejects a database with mismatching reference symbols.
"""
import argparse
import json
from pathlib import Path
import sys

RANGES = (
    ("TurnAuthEvent", 0x1071004FC, 0x1071007C0, "TurnAuthEventC1E"),
    ("GetTurnAuthResponse", 0x106D5D99A, 0x106D5DD80, "GetTurnAuthResponse"),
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
    evidence = {"referenceBuild": "0.735 Mac Studio", "desktopBuild": "0.712 Windows",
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
    (args.output / "evidence.json").write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    print(f"Extracted {len(evidence['functions'])} bounded native reference ranges; no IDA/Ghidra runtime used.")


if __name__ == "__main__":
    main()
