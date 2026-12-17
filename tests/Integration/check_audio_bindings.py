"""Verify a reviewed audio index against the published, isolated MCP host."""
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
    return rpc(runtime, home, [("tools/call", {"name": "audio.bindings", "arguments": kwargs})])[0]


def data(result):
    require(not result["isError"], str(result))
    return result["structuredContent"]["data"]


def error(result, code):
    require(result["isError"] and result["structuredContent"]["error"]["code"] == code, str(result))


def check(runtime, index, pack):
    contract = json.loads((ROOT / "package/contract.json").read_bytes())["methods"]["audio.bindings"]["params"]
    profile = json.loads((ROOT / "profiles/cn.json").read_bytes())
    with tempfile.TemporaryDirectory(prefix="wla-audio-contract-") as temp:
        home = Path(temp)
        listed = rpc(runtime, home, [("tools/list", {})])[0]["tools"]
        schema = next(t["inputSchema"] for t in listed if t["name"] == "audio.bindings")
        require(schema["additionalProperties"] == contract["additionalProperties"] and
                schema["required"] == contract["required"] and
                schema["properties"].keys() == contract["properties"].keys(), "Schema fields mismatch")
        for key, spec in contract["properties"].items():
            for attr, value in spec.items():
                require(schema["properties"][key].get(attr) == value, f"Schema mismatch {key}.{attr}")
        error(call(runtime, home, path=str(index)), "INVALID_ARGUMENT")
        error(call(runtime, home), "AUDIO_INDEX_MISSING")
        target = home / "audio-bindings.json"
        shutil.copyfile(index, target)
        target.write_bytes(target.read_bytes() + b" ")
        error(call(runtime, home), "INVALID_AUDIO_INDEX")
        shutil.copyfile(index, target)
        first = data(call(runtime, home, limit=100))
        require(first["indexSha256"] == profile["audioIndexSha256"], "Index fingerprint")
        require(all(x["name"] is None for x in first["items"]), "Unexpected names without pack")
        summaries = {x["type"]: x for x in first["summary"]}
        require(summaries["sfx"]["total"] == summaries["sfx"]["bound"] == 2047 and
                summaries["music"]["total"] == summaries["music"]["bound"] == 207, "Unexpected binding coverage")
        next_page = data(call(runtime, home, offset=100, limit=100))
        require(next_page["offset"] == 100 and next_page["items"] and
                (first["items"][-1]["type"], first["items"][-1]["id"]) !=
                (next_page["items"][0]["type"], next_page["items"][0]["id"]), "Pagination failed")
        all_items = list(first["items"]) + list(next_page["items"])
        requests = [("tools/call", {"name": "audio.bindings", "arguments": {"offset": offset, "limit": 100}})
                    for offset in range(200, first["total"], 100)]
        for result in rpc(runtime, home, requests):
            all_items.extend(data(result)["items"])
        require(len(all_items) == first["total"], "Missing page items")
        require(all(x["status"] == "bound" and x["media"] and
                    all(m.get("soundId") is not None or m.get("trackId") is not None for m in x["media"])
                    for x in all_items), "Incomplete media binding")
        for kind in ("sfx", "music"):
            rows = data(call(runtime, home, type=kind, query="10001", limit=100))["items"]
            require(any(x["id"] == "10001" and x["type"] == kind for x in rows), "Same ID type filtering")
        sound = next(x for x in all_items if x["type"] == "sfx" and x["id"] == "10001")
        music = next(x for x in all_items if x["type"] == "music" and x["id"] == "10001")
        require({m["mediaId"] for m in sound["media"]} != {m["mediaId"] for m in music["media"]}, "Same ID media conflated")
        require(any(x["type"] == "sfx" and x["id"] == "51097" for x in all_items), "Missing new 7.3 sound 51097")
        for query in (str(sound["eventId"]), str(sound["media"][0]["mediaId"])):
            rows = data(call(runtime, home, type="sfx", query=query, limit=100))["items"]
            require(any(x["id"] == "10001" for x in rows), "Event or media ID lookup failed")
        (home / "data").mkdir()
        shutil.copytree(pack, home / "data/current")
        requests = [("tools/call", {"name": "audio.bindings", "arguments": {"offset": offset, "limit": 100}})
                    for offset in range(0, first["total"], 100)]
        enriched = [item for result in rpc(runtime, home, requests) for item in data(result)["items"]]
        require(len(enriched) == 2254 and all(x["name"] for x in enriched), "Missing pack names")
        require([(x["type"], x["id"]) for x in enriched] ==
                [(x["type"], x["id"]) for x in all_items], "Pack changed index membership")
    print("Audio MCP schema, integrity, pagination, type isolation and pack enrichment passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("runtime", "index", "pack"):
        parser.add_argument("--" + name, type=Path, required=True)
    args = parser.parse_args()
    check(*(getattr(args, name).resolve(strict=True) for name in ("runtime", "index", "pack")))
