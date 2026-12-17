"""Check the published visual query contract with an isolated home."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]


def require(condition, detail):
    if not condition:
        raise RuntimeError(detail)


def rpc(runtime, home, requests):
    env = dict(os.environ, WLA_SANDBOX_HOME=str(home))
    lines = [dict(jsonrpc="2.0", id=i + 1, method=m, params=p)
             for i, (m, p) in enumerate(requests)]
    run = subprocess.run([runtime / "Miliastra.Bridge.exe"], input="\n".join(map(json.dumps, lines)) + "\n",
                         capture_output=True, text=True, encoding="utf8", check=True, timeout=120, env=env)
    replies = [json.loads(line) for line in run.stdout.splitlines()]
    require(len(replies) == len(lines) and all("result" in r for r in replies), "RPC failure")
    return [r["result"] for r in replies]


def call(runtime, home, **kwargs):
    return rpc(runtime, home, [("tools/call", {"name": "visual.bindings", "arguments": kwargs})])[0]


def data(result):
    require(not result["isError"], str(result))
    return result["structuredContent"]["data"]


def error(result, code):
    require(result["isError"] and result["structuredContent"]["error"]["code"] == code, str(result))


def check(runtime, index, pack):
    contract = json.loads((ROOT / "package/contract.json").read_bytes())["methods"]["visual.bindings"]["params"]
    profile = json.loads((ROOT / "profiles/cn.json").read_bytes())
    with tempfile.TemporaryDirectory(prefix="wla-visual-contract-") as temp:
        home = Path(temp)
        listed = rpc(runtime, home, [("tools/list", {})])[0]["tools"]
        schema = next(t["inputSchema"] for t in listed if t["name"] == "visual.bindings")
        require(schema["additionalProperties"] == contract["additionalProperties"] and
                schema["required"] == contract["required"] and
                schema["properties"].keys() == contract["properties"].keys(), "Schema fields mismatch")
        for key, spec in contract["properties"].items():
            for attr, value in spec.items():
                require(schema["properties"][key].get(attr) == value, f"Schema mismatch {key}.{attr}")
        error(call(runtime, home, path=str(index)), "INVALID_ARGUMENT")
        error(call(runtime, home, type="sfx"), "INVALID_ARGUMENT")
        error(call(runtime, home, limit=101), "INVALID_ARGUMENT")
        error(call(runtime, home), "VISUAL_INDEX_MISSING")
        target = home / "visual-bindings.json"
        shutil.copyfile(index, target)
        target.write_bytes(target.read_bytes() + b" ")
        error(call(runtime, home), "INVALID_VISUAL_INDEX")
        shutil.copyfile(index, target)
        first = data(call(runtime, home, limit=100))
        require(first["indexSha256"] == profile["visualIndexSha256"], "Index fingerprint")
        expected = {"icon": 951, "effect": 3569, "object": 3341, "image": 1730, "ui_effect": 196}
        require({x["type"]: x["total"] for x in first["summary"]} == expected, "Unexpected coverage")
        require(first["total"] == sum(expected.values()), "Unexpected total")
        requests = [("tools/call", {"name": "visual.bindings", "arguments": {"offset": offset, "limit": 100}})
                    for offset in range(0, first["total"], 100)]
        pages = [data(r) for r in rpc(runtime, home, requests)]
        items = []
        for page_no, page in enumerate(pages):
            require(page["offset"] == page_no * 100 and len(page["previews"]) == len(page["items"]), "Invalid page")
            require(all((item["type"], item["id"]) == (preview["type"], preview["id"])
                        for item, preview in zip(page["items"], page["previews"])), "Preview mismatch")
            require(all("path" not in p for p in page["previews"]), "Preview exposes a path")
            items.extend(page["items"])
        ids = [(x["type"], x["id"]) for x in items]
        require(len(ids) == len(set(ids)) == first["total"], "Missing or duplicate page entries")
        for kind, count in expected.items():
            page = data(call(runtime, home, type=kind, limit=1, verify=True))
            require(page["total"] == count and page["items"][0]["type"] == kind, "Type filter failed")
        for kind, item_id in (("image", "112057"), ("image", "112058"), ("ui_effect", "10001001")):
            rows = data(call(runtime, home, type=kind, query=item_id))["items"]
            require(any(x["id"] == item_id for x in rows), "Known ID missing")
        effect = next(x for x in items if x["type"] == "ui_effect" and x["id"] == "10001001")
        require(effect["resourceId"] == "200001" and effect["assetName"] == "Eff_UI_Gcg_MaxEnergy_Electric", "UI effect binding changed")
        image = next(x for x in items if x["type"] == "image" and x["id"] == "100001")
        require(image["resourceKey"] == "16415238974626962493" and image["assetName"] == "UI_UGC_CustomShape_Square", "UI image binding changed")
        (home / "data").mkdir()
        shutil.copytree(pack, home / "data/current")
        enriched = data(call(runtime, home, limit=100))
        require([(x["type"], x["id"]) for x in enriched["items"]] == ids[:100], "Pack changed index membership")
        manifest = home / "data/current/manifest.json"
        manifest.write_bytes(manifest.read_bytes() + b"invalid")
        error(call(runtime, home), "INVALID_DATA_PACK")
    print("Visual MCP schema, integrity, pagination, type isolation and pack checks passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("runtime", "index", "pack"):
        parser.add_argument("--" + name, type=Path, required=True)
    args = parser.parse_args()
    check(*(getattr(args, name).resolve(strict=True) for name in ("runtime", "index", "pack")))
