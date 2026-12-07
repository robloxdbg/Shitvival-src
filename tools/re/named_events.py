"""Named remote events from the 0.735 Mac decomp: EventDesc<RBX::Class, void ()(args), rbx::remote_signal...> with a3: "Name"."""
import os, re, sys, collections

root = r"C:\Users\Administrator\Downloads\0.735-full"
head = re.compile(r"RBX::Reflection::EventDesc<RBX::(\w+),void \(\)\((.*?)\),rbx::remote_signal<")
name = re.compile(r'^\s*a3: "(\w+)"')
events = collections.OrderedDict()
for d, _, files in os.walk(root):
    for fn in files:
        p = os.path.join(d, fn)
        with open(p, encoding="utf8", errors="replace") as f:
            lines = f.read().split("\n")
        for i, line in enumerate(lines):
            m = head.search(line)
            if not m:
                continue
            for j in range(i + 1, min(i + 6, len(lines))):
                n = name.match(lines[j])
                if n:
                    events[(m.group(1), n.group(1))] = m.group(2)
                    break
for (cls, ev), sig in sorted(events.items()):
    print(f"{cls}.{ev}({sig})")
print("named remote events:", len(events), file=sys.stderr)
