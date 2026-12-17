"""Reconstruct node definitions from the installed editor's local Resource/Json."""
from pathlib import Path
import argparse
import json
from archive import fields

DECODE = bytes(i ^ 0xe5 for i in range(256))

def decoded(path):
    return path.read_bytes().translate(DECODE)

def one(rows, number, wire):
    matches = [v for k, w, v in rows if k == number and w == wire]
    if len(matches) != 1:
        raise ValueError(f"expected one field {number}/{wire}")
    return matches[0]

def build(root):
    node_files = sorted((root / 'Beyond' / 'Node').glob('*.mihoyobin'))
    text_files = sorted((root / 'TextMap' / 'CHS').glob('*.mihoyobin'))
    if not node_files or not text_files:
        raise ValueError('missing node or CHS files')
    texts = {}
    for path in text_files:
        for k, w, entry in fields(decoded(path)):
            if (k, w) != (2, 2):
                continue
            row = list(fields(entry))
            h = one(row, 2, 0)
            texts_values = [v for k,w,v in row if (k,w) == (3,2)]
            if len(texts_values) > 1: raise ValueError('duplicate text value')
            text = (texts_values[0] if texts_values else b'').decode('utf-8')
            if h in texts and texts[h] != text:
                raise ValueError('conflicting text hash')
            texts[h] = text
    result = {}
    seen_keys = set()
    for path in node_files:
        body = list(fields(decoded(path)))
        envelopes = [list(fields(v)) for k,w,v in body if (k,w) == (4,2)]
        keys = [one(envelope, 1, 2) for envelope in envelopes]
        primary = keys[0] if keys else b''
        if not keys:
            raise ValueError('node lacks native keys')
        key_fields = list(fields(primary))
        identifier = str(one(key_fields, 5, 0))
        if any(str(one(list(fields(key)), 5, 0)) != identifier for key in keys):
            raise ValueError('inconsistent node key IDs')
        if len(set(keys)) != len(keys) or any(key in seen_keys for key in keys):
            raise ValueError('duplicate native key')
        seen_keys.update(keys)
        if identifier in result:
            raise ValueError('duplicate node id')
        all_fields = key_fields + [(k,w,v) for k,w,v in body if (k,w) != (4,2)]
        serial = [[k,w,v.hex() if isinstance(v,bytes) else v] for k,w,v in all_fields]
        hashes = [[k,v] for k,w,v in all_fields if k in (206,207) and w == 0]
        result[identifier] = dict(fields=serial, hashes=hashes,
            text=[[k,v,texts[v]] for k,v in hashes if texts.get(v)],
            families=list(dict.fromkeys(one(list(fields(key)),2,0) for key in keys)),
            nativeKeys=[key.hex() for key in keys])
    return dict(sorted(result.items(), key=lambda x:int(x[0])))

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--editor-json', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    root = args.editor_json.resolve(strict=True)
    output = args.output.resolve()
    # For the installed layout, protect the entire game directory as well.
    game = root.parents[3] if tuple(x.lower() for x in root.parts[-4:]) == ('beyondassets', 'beyondassisteditor', 'resource', 'json') else root
    if output.is_relative_to(game):
        raise ValueError('output must be outside the input game directory')
    data = build(root)
    with output.open('x', encoding='utf-8', newline='\n') as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
    print(f'Generated {len(data)} nodes')

if __name__ == '__main__':
    main()
