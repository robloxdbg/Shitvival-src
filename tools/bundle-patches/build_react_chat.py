from pathlib import Path
import hashlib,json
root=Path(__file__).resolve().parents[2]
ledger=json.loads((root/'docs/bundle-patches/react-chat.json').read_text())
source=root/ledger['source']; original=source.read_bytes()
assert hashlib.sha256(original).hexdigest()==ledger['sourceSha256'], 'Capture changed: review the Chat patch first.'
s=original.decode()
for patch in ledger['patches']:
    assert s.count(patch['old'])==1, 'Chat render gate changed or repeated.'
    s=s.replace(patch['old'],patch['new'],1)
output=s.encode()
assert hashlib.sha256(output).hexdigest()==ledger['outputSha256'], 'Unexpected output: review the patch ledger.'
(root/ledger['output']).write_bytes(output)
