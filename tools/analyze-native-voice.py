"""Extract voice functions by name from the supplied symbol DB (no IDA/Ghidra).

Writes annotated assembly plus, per function, the ordered list of calls and string
references. Nothing here is decompiled C. A function's end is taken to be the next
named address (capped), so trailing cold blocks stored elsewhere are not included.
Enumerating the names takes over 10 minutes once; the result is cached.
"""
import argparse
import bisect
import json
import pickle
import re
import sys
from pathlib import Path

DEFAULT = (
    r"^__ZN3RBX9VoiceChat(9joinVoice|11rejoinVoice|18updateTurnAuthInfo|37initializeServerVoiceChatControlPlane)",
    r"^__ZN3RBX16VoiceChatService\d+(joinVoice|rejoinVoice|updateTurnAuthInfo|initializeServer|trigger)",
    r"^__ZN3RBX33VoiceChatClientGameDataClientImpl\d+(onSignal(JoinedVoice|UserTurnAuth|Publishing|Subscription)|send)",
    r"^__ZN3RBX5Voice17RobloxAudioDevice\d+(Check|Request)MicrophonePermission",
    r"^__ZN3RBX5Voice26RecordingDevicePermissions",
    r"^__ZNK3RBX5Voice13SessionConfig27clientSdpCompressionEnabled",
    r"^__ZN3RBX6Player\d+checkVoiceChatService",
    r"(?i)^__ZN3RBX\w{0,40}\d+(de)?compressSdp",
)


def load_names(symbols, cache, idblib):
    if cache.is_file():
        return pickle.loads(cache.read_bytes())  # our own cache file only
    with symbols.open("rb") as stream:
        database = idblib.IDBFile(stream)
        id0 = database.getsection(idblib.ID0File)
        names = []
        for address in database.getsection(idblib.NAMFile).allnames():
            name = id0.name(address)
            if name:
                names.append((address, name))
    names.sort()
    cache.parent.mkdir(parents=True, exist_ok=True)
    cache.write_bytes(pickle.dumps(names))
    return names


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--symbols", type=Path, default=Path(r"C:\Users\Administrator\Downloads\RobloxStudioSymbols2026.i64"))
    parser.add_argument("--idb-library", type=Path, default=Path(r"C:\ryzon-local\pyidbutil"))
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--cache", type=Path, help="name cache (default: <output>/names.pkl)")
    parser.add_argument("--match", action="append", help="regex on mangled names; replaces the voice defaults")
    parser.add_argument("--max-bytes", type=int, default=16384)
    args = parser.parse_args()
    sys.path.insert(0, str(args.idb_library))
    import idblib
    from capstone import Cs, CS_ARCH_X86, CS_MODE_64, CS_OP_MEM, CS_OP_IMM
    from capstone.x86_const import X86_REG_RIP

    args.output.mkdir(parents=True, exist_ok=True)
    names = load_names(args.symbols, args.cache or args.output / "names.pkl", idblib)
    addresses = [address for address, _ in names]
    table = dict(names)
    patterns = [re.compile(p) for p in (args.match or DEFAULT)]
    wanted = [(a, n) for a, n in names if any(p.search(n) for p in patterns)]

    index = []
    with args.symbols.open("rb") as stream:
        image = idblib.IDBFile(stream).getsection(idblib.ID1File)

        def string(address):
            if not image.find_segment(address):
                return None
            raw = bytearray()
            for ea in range(address, min(address + 160, image.segEnd(address))):
                byte = image.getFlags(ea) & 255
                if not byte:
                    break
                raw.append(byte)
            return raw.decode("ascii") if len(raw) > 1 and all(32 <= b < 127 for b in raw) else None

        engine = Cs(CS_ARCH_X86, CS_MODE_64)
        engine.detail = True
        for number, (start, name) in enumerate(wanted):
            if not image.find_segment(start):
                continue
            following = bisect.bisect_right(addresses, start)
            end = min(addresses[following] if following < len(addresses) else start + args.max_bytes,
                      start + args.max_bytes, image.segEnd(start))
            code = bytes(image.getFlags(ea) & 255 for ea in range(start, end))
            lines, trace = [], []
            for instruction in engine.disasm(code, start):
                notes = []
                for operand in instruction.operands:
                    target = None
                    if operand.type == CS_OP_MEM and operand.mem.base == X86_REG_RIP:
                        target = instruction.address + instruction.size + operand.mem.disp
                    elif operand.type == CS_OP_IMM and instruction.mnemonic in ("call", "jmp"):
                        target = operand.imm
                    if target is None or start <= target < end:
                        continue
                    symbol = table.get(target)
                    if symbol:
                        notes.append(symbol)
                        if instruction.mnemonic in ("call", "jmp"):
                            trace.append({"at": hex(instruction.address), "call": symbol})
                    if instruction.mnemonic == "lea":
                        value = string(target)
                        if value:
                            notes.append(repr(value))
                            trace.append({"at": hex(instruction.address), "string": value})
                lines.append(f"{instruction.address:016x} {instruction.mnemonic:8} {instruction.op_str}"
                             + (" ; " + " | ".join(notes) if notes else ""))
            file = f"{number:03d}_{start:x}.asm"
            (args.output / file).write_text(f"; {name}\n" + "\n".join(lines) + "\n", encoding="utf-8")
            index.append({"file": file, "symbol": name, "start": hex(start), "bytes": end - start,
                          "truncated": end - start >= args.max_bytes, "trace": trace})
    (args.output / "index.json").write_text(json.dumps({
        "referenceBuild": "0.735 Mac Studio", "desktopBuild": "0.712 Windows",
        "kind": "annotated assembly and call/string traces; not decompiled C",
        "functions": index}, indent=1) + "\n", encoding="utf-8")
    print(f"Extracted {len(index)} functions.")


if __name__ == "__main__":
    main()
