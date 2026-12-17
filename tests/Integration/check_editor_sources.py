"""Exercise the published MCP and installed-data contract without opening a level."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]


def require(condition, detail):
    if not condition:
        raise RuntimeError(detail)


def check(runtime, game):
    profile = json.loads((ROOT / "profiles/cn.json").read_bytes())
    contract = json.loads((ROOT / "package/contract.json").read_bytes())["methods"]
    summary = json.loads(subprocess.check_output(
        [runtime / "Miliastra.Data.Cli.exe", "inspect-game", game], timeout=90))
    require(summary["baselineSha256"] is None, "CLI silently used a data pack")
    require(summary["sourceSha256"] == profile["editorSourceSha256"], "Wrong input fingerprint")
    require((summary["nodes"], summary["nativeKeys"], summary["prefabs"], summary["models"])
            == (832, 951, 3341, 3338), "Unexpected 7.3 editor coverage")
    require(summary["inputFiles"] == 4175, "Unexpected input count")

    version = json.loads(subprocess.check_output(
        [runtime / "Miliastra.Data.Cli.exe", "check-version", game], timeout=90))
    require(version["status"] == "verified" and version["sourceSha256"] == summary["sourceSha256"],
            "Version check did not verify the same local sources")
    require(version["editorVersion"] == version["expectedEditorVersion"] == profile["dataVersion"],
            "Expected and actual versions disagree")

    requests = []
    def request(method, **params):
        requests.append({"jsonrpc": "2.0", "method": method, "id": len(requests) + 1, "params": params})

    request("initialize", protocolVersion="2025-03-26", capabilities={},
            clientInfo={"name": "wla-source-check", "version": "1"})
    request("tools/list")
    queries = [
        ("data.sources", {}),
        ("sources.search", {"type": "node_definition", "query": "获取节点图变量", "limit": 10}),
        ("node.definition", {"id": "337", "source": "editor"}),
        ("sources.search", {"type": "object", "query": "10003001", "limit": 1}),
        ("sources.search", {"type": "object", "query": "20001224"}),
        ("sources.search", {"type": "object", "query": "1000000", "limit": 1}),
        ("data.check_version", {}),
        ("data.check_version", {"gamePath": str(game)}),
        ("data.sources", {"gamePath": str(game)}),
        ("sources.search", {"type": "object", "limit": 101}),
        ("node.definition", {"id": "337", "source": "editor", "root": str(game)}),
    ]
    for name, arguments in queries:
        request("tools/call", name=name, arguments=arguments)
    lines = [json.dumps(r) for r in requests]
    lines.insert(1, json.dumps({"jsonrpc": "2.0", "method": "notifications/initialized"}))
    with tempfile.TemporaryDirectory(prefix="wla-sources-") as d:
        home = Path(d)
        (home / "game-path.txt").write_text(str(game), encoding="utf8")
        env = dict(os.environ, WLA_SANDBOX_HOME=d)
        run = subprocess.run([runtime / "Miliastra.Bridge.exe"], input="\n".join(lines) + "\n",
                             capture_output=True, text=True, encoding="utf8", timeout=120,
                             check=True, env=env)
        require(not (home / "data").exists(), "Read-only lookup populated a pack")
        replies = [json.loads(line) for line in run.stdout.splitlines()]
        require([r["id"] for r in replies] == [r["id"] for r in requests], "RPC framing")
        require(all("result" in r for r in replies), "Unexpected transport-level failure")
        tools = {t["name"]: t["inputSchema"] for t in replies[1]["result"]["tools"]}
        require("data.compare" not in tools, "Untrusted callers must not select arbitrary paths")
        for name in ("data.check_version", "data.sources", "sources.search", "node.definition"):
            schema = tools[name]
            expected = contract[name]["params"]
            require(set(schema["required"]) == set(expected["required"]), name + " required fields")
            require(schema["properties"].keys() == expected["properties"].keys(), name + " arguments")
            for field, spec in expected["properties"].items():
                for attr, value in spec.items():
                    actual = schema["properties"][field].get(attr)
                    equal = set(actual or []) == set(value) if attr == "enum" else actual == value
                    require(equal, f"{name}.{field} contract mismatch at {attr}")

        results = [reply["result"] for reply in replies[2:]]
        for result in results[:6]:
            require(not result["isError"], str(result["structuredContent"].get("error")))
        data = [r["structuredContent"]["data"] for r in results[:6]]
        require(data[0] == summary, "CLI and MCP disagree")
        require(all(r["sourceSha256"] == summary["sourceSha256"] for r in data), "Mixed source")
        require(any(r["id"] == "337" for r in data[1]["items"]), "Chinese node search")
        require(data[2]["node"]["name"] == "获取节点图变量", "Missing native node name")
        item = data[3]["items"][0]
        require(item["id"] == "10003001" and item["kind"] == 1402 and item["modelId"] == 20001224,
                "Native prefab fields")
        require(not item.get("name") and not item.get("body"), "Enrichment or raw bytes leaked")
        require(any(r["id"] == "10003001" for r in data[4]["items"]), "Model lookup")
        require(data[5]["items"][0].get("modelId") is None, "Unverified model inferred")
        require(not results[6]["isError"] and results[6]["structuredContent"]["data"] == version,
                "Snapshot-free version reports differ between MCP and CLI")
        for result in results[7:]:
            require(result["isError"] and result["structuredContent"]["error"]["code"] == "INVALID_ARGUMENT",
                    "Unexpected path or invalid limit accepted")
    print("Snapshot-free CLI, MCP and WLA contracts verified against the same editor sources.")


def check_integrity(runtime, game, supplement):
    """Use an isolated copy of the reviewed input subset. Never edit the game installation."""
    import hashlib
    import shutil

    cli = runtime / "Miliastra.Data.Cli.exe"
    editor = game / "BeyondAssets/BeyondAssistEditor"
    data = editor / "Resource/Json"
    inputs = [editor / "BeyondEditor.dll"]
    for folder in ("Beyond/Node", "Beyond/Official/OfficialPrefab", "TextMap/CHS"):
        inputs.extend(sorted((data / folder).glob("*.mihoyobin")))
    with tempfile.TemporaryDirectory(prefix="wla-source-fixture-") as d:
        fixture = Path(d) / "editor fixture"
        originals = []
        for source in inputs:
            relative = source.relative_to(game)
            target = fixture / relative
            target.parent.mkdir(exist_ok=True, parents=True)
            shutil.copyfile(source, target)
            originals.append({"remoteName": relative.as_posix(),
                              "md5": hashlib.md5(target.read_bytes(), usedforsecurity=False).hexdigest()})
        manifest = fixture / "beyond_pkg_version"

        def emit_manifest():
            manifest.write_text("\n".join(map(json.dumps, reversed(originals))) + "\n\n", encoding="utf-8-sig")

        def reject(*args):
            r = subprocess.run([cli, *args], capture_output=True, timeout=60)
            require(r.returncode != 0 and r.stderr, "Unexpected success on invalid test data")

        emit_manifest()
        version = json.loads((ROOT / "profiles/cn.json").read_bytes())["dataVersion"]
        config = f"game_version={version.rsplit('.', 1)[0]}\nwpf_version={version}\n"
        (fixture / "config.ini").write_text(config, encoding="utf-8-sig")
        def status():
            return json.loads(subprocess.check_output([cli, "check-version", fixture], timeout=60))

        require(status()["status"] == "verified", "Clean editor fixture not recognized")
        future = "99.0.0.1"
        (fixture / "config.ini").write_text(f"game_version=99.0.0\nwpf_version={future}\n", encoding="utf-8")
        change = status()
        require(change["status"] == "versionChanged" and change["editorVersion"] == future
                and change["expectedEditorVersion"] == version and not change.get("sourceSha256"),
                "Unknown version should be reported without endorsing its contents")
        reject("inspect-game", fixture)
        (fixture / "config.ini").write_text(config, encoding="utf-8-sig")
        expected = json.loads(subprocess.check_output([cli, "inspect-game", fixture], timeout=60))
        require(expected["inputFiles"] == len(inputs), "Unrelated settings changed the binding")
        forbidden = fixture / "must-not-create"
        reject("bind-game", fixture, supplement, forbidden)
        require(not forbidden.exists(), "Output inside installation")
        extra = fixture / originals[1]["remoteName"]
        duplicate = extra.with_name("unexpected.mihoyobin")
        duplicate.write_bytes(extra.read_bytes())
        reject("inspect-game", fixture)
        duplicate.unlink()
        extra.write_bytes(extra.read_bytes() + b" ")
        require(status()["status"] == "sourceChanged", "Changed source reported as verified")
        reject("inspect-game", fixture)
        originals[1]["md5"] = hashlib.md5(extra.read_bytes(), usedforsecurity=False).hexdigest()
        emit_manifest()
        reject("inspect-game", fixture)
        forged = status()
        require(forged["status"] == "sourceChanged" and forged.get("sourceSha256") != expected["sourceSha256"],
                "Manifest rewrite concealed a source change")
        output = Path(d) / "candidate"
        reject("bind-game", fixture, supplement, output)
        require(not output.exists(), "Corrupt sources left a candidate")
    print("Source drift, forged manifest, extra files and protected-output checks passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--verify-rejection", type=Path, metavar="SUPPLEMENT",
                        help="Check invalid inputs on an isolated fixture with this approved supplement")
    args = parser.parse_args()
    check(args.runtime.resolve(strict=True), args.game_root.resolve(strict=True))
    if args.verify_rejection:
        check_integrity(args.runtime.resolve(strict=True), args.game_root.resolve(strict=True),
                        args.verify_rejection.resolve(strict=True))
