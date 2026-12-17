import {
  copyFile,
  lstat,
  mkdir,
  mkdtemp,
  readFile,
  readdir,
  realpath,
} from "node:fs/promises";
import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import path from "node:path";
import { finishPackage } from "../../../../packages/plugin-tools/pack.mjs";

const root = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "../..",
);
const manifest = JSON.parse(await readFile(path.join(root, "package/manifest.json"), "utf8"));
if (manifest.id !== "wla_miliastra_sandbox" || !/^\d+\.\d+\.\d+$/.test(manifest.version)) {
  throw new Error("Invalid plugin identity or version");
}
for (const relative of ["package.json", "ui/package.json"]) {
  const info = JSON.parse(await readFile(path.join(root, relative), "utf8"));
  if (info.version !== manifest.version) throw new Error(`Version mismatch in ${relative}`);
}
const args = process.argv.slice(2);
if (
  args.length &&
  (args.length !== 2 || !["--runtime", "--check-runtime"].includes(args[0]))
) {
  throw new Error(
    "Usage: node scripts/plugin/build.mjs [--runtime DIRECTORY | --check-runtime DIRECTORY]",
  );
}
const runtime = path.resolve(root, args[1] ?? "artifacts/runtime");
const allowed = new Set(
  JSON.parse(
    await readFile(
      path.join(root, "scripts/plugin/runtime-allowed.json"),
      "utf8",
    ),
  ),
);
// These are intentionally ignored: trusted scripts are staged from this repository.
const ignored = new Set([
  "setup.ps1",
  "launch.ps1",
  "online.ps1",
  "environment.ps1",
  "online-session.ps1",
  "createdump.exe",
]);
const required = [
  "Miliastra.Bridge.exe",
  "Miliastra.Bridge.dll",
  "NativeSession.exe",
  "NativeSession.dll",
  "Miliastra.Data.Cli.exe",
  "Miliastra.Data.Cli.dll",
  "canvas/OfflineCanvas.dll",
  "canvas/MiliastraGameCanvas73.dll",
  "canvas/MiliastraGameRouter73.dll",
  "canvas/editor-profile.json",
];
const files = [];
async function inspect(dir, prefix = "") {
  const metadata = await lstat(dir);
  if (!metadata.isDirectory() || metadata.isSymbolicLink())
    throw new Error(`Invalid runtime directory: ${dir}`);
  for (const entry of await readdir(dir, { withFileTypes: true })) {
    const relative = prefix ? `${prefix}/${entry.name}` : entry.name;
    const full = path.join(dir, entry.name);
    const st = await lstat(full);
    if (st.isSymbolicLink())
      throw new Error(`Runtime links are forbidden: ${relative}`);
    if (st.isDirectory()) {
      await inspect(full, relative);
      continue;
    }
    if (!st.isFile())
      throw new Error(`Runtime special file is forbidden: ${relative}`);
    if (ignored.has(relative)) continue;
    if (!allowed.has(relative))
      throw new Error(`Runtime file is not on the approved list: ${relative}`);
    if (st.size > 128 * 1024 * 1024)
      throw new Error(`Runtime file exceeds the size limit: ${relative}`);
    const bytes = await readFile(full);
    if (
      /\.(dll|exe)$/i.test(relative) &&
      (bytes[0] !== 0x4d || bytes[1] !== 0x5a)
    )
      throw new Error(`Invalid Windows binary: ${relative}`);
    if (relative.endsWith(".json")) {
      try {
        JSON.parse(bytes.toString("utf8").replace(/^\uFEFF/, ""));
      } catch {
        throw new Error(`Invalid JSON: ${relative}`);
      }
    }
    files.push(relative);
  }
}
await inspect(runtime);
for (const name of required)
  if (!files.includes(name))
    throw new Error(`Required runtime file is missing: ${name}`);
if (files.length > 2048) throw new Error("Runtime has too many files");
if (args[0] === "--check-runtime") {
  console.log(`Validated ${files.length} runtime files`);
  process.exit(0);
}
const target = path.join(root, "target");
await mkdir(target, { recursive: true });
const targetInfo = await lstat(target);
if (!targetInfo.isDirectory() || targetInfo.isSymbolicLink())
  throw new Error("Plugin target must be an ordinary directory");
const targetReal = await realpath(target);
if (
  path.resolve(targetReal).toLowerCase() !== path.resolve(target).toLowerCase()
)
  throw new Error("Plugin target cannot be a link or junction");
function run(command, argv = []) {
  const p = spawnSync(command, argv, {
    cwd: root,
    stdio: "inherit",
    shell: argv.length === 0,
  });
  if (p.error) throw p.error;
  if (p.status !== 0) throw new Error(`${command} failed: ${p.status}`);
}
run("cargo", [
  "build",
  "--release",
  "--locked",
  "--target-dir",
  path.join(root, "target"),
]);
// Both pnpm commands are fixed literals. No user-controlled arguments reach the shell.
run("pnpm --dir ui run typecheck");
run("pnpm --dir ui run build");
const stage = await mkdtemp(path.join(targetReal, "plugin-stage-"));
const stageInfo = await lstat(stage);
if (
  !stageInfo.isDirectory() ||
  stageInfo.isSymbolicLink() ||
  path.dirname(await realpath(stage)).toLowerCase() !== targetReal.toLowerCase()
)
  throw new Error("Invalid package stage");
async function copy(source, relative) {
  const destination = path.join(stage, ...relative.split("/"));
  await mkdir(path.dirname(destination), { recursive: true });
  await copyFile(source, destination);
}
await copy(path.join(root, "package/manifest.json"), "manifest.json");
await copy(path.join(root, "package/contract.json"), "contract.json");
await copy(
  path.join(root, "target/release/wla-miliastra-sandbox.exe"),
  "backend/wla-miliastra-sandbox.exe",
);
for (const name of files)
  await copy(path.join(runtime, ...name.split("/")), `backend/runtime/${name}`);
for (const name of ["setup.ps1", "launch.ps1", "online.ps1"])
  await copy(
    path.join(root, "scripts/runtime", name),
    `backend/runtime/${name}`,
  );
async function copyUi(dir, prefix = "") {
  for (const entry of await readdir(dir, { withFileTypes: true })) {
    const relative = prefix ? `${prefix}/${entry.name}` : entry.name;
    const source = path.join(dir, entry.name);
    const info = await lstat(source);
    if (info.isSymbolicLink())
      throw new Error(`UI link forbidden: ${relative}`);
    if (info.isDirectory()) await copyUi(source, relative);
    else if (info.isFile()) await copy(source, `ui/${relative}`);
    else throw new Error(`UI special file forbidden: ${relative}`);
  }
}
await copyUi(path.join(root, "ui/dist"));
const result = await finishPackage({
  root,
  stage,
  signing: "none",
  archivePath: path.join(
    target,
    `${manifest.id}-${manifest.version}-windows-x86_64.wplug`,
  ),
});
console.log(
  `Local unsigned package: ${result.archivePath} SHA256 ${result.sha256}`,
);
