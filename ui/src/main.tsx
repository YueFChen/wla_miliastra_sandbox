import React, { useEffect, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
import {
  host,
  type Session,
  type BridgeReply,
  type Environment,
} from "./api.ts";
import "@wonderland/ui/plugin.css";
import "./style.css";
import { DataWorkbench } from "./DataWorkbench.tsx";
import { LevelWorkbench } from "./LevelWorkbench.tsx";
import { ResultView } from "./ResultView.tsx";
import { confirmDialog } from "@wonderland/ui";

type Workspace = {
  levelPath: string;
  sourcePath: string;
  levelId: string;
  modifiedAt: string;
  hasLua: boolean;
};
type WorkspaceList = { items: Workspace[]; skipped: number };
function App() {
  const [env, setEnv] = useState<Environment | null>(null);
  const [sessions, setSessions] = useState<Session[]>([]);
  const [selected, setSelected] = useState("");
  const [path, setPath] = useState("");
  const [luaPath, setLuaPath] = useState("");
  const [gamePath, setGamePath] = useState("");
  const [dataPack, setDataPack] = useState("");
  const [destination, setDestination] = useState("");
  const [workspaces, setWorkspaces] = useState<WorkspaceList | null>(null);
  const [workspaceFilter, setWorkspaceFilter] = useState("");
  const [exported, setExported] = useState<{
    session: string;
    levelPath: string;
    files: number;
  } | null>(null);
  const [view, setView] = useState("会话");
  const [result, setResult] = useState<{ view: string; value: unknown } | null>(
    null,
  );
  const [busy, setBusy] = useState("");
  const [error, setError] = useState("");
  const [backupId, setBackupId] = useState("");
  const [backupLabel, setBackupLabel] = useState("");
  const [restorePreview, setRestorePreview] = useState("");
  const current = sessions.find((x) => x.session === selected);
  const currentRef = useRef(current);
  currentRef.current = current;
  const selectedRef = useRef(selected);
  selectedRef.current = selected;
  const initGame = useRef(false);
  function clearSessionData() {
    setResult(null);
    setExported(null);
    setBackupId("");
    setRestorePreview("");
  }
  async function refresh(preferred?: string) {
    const [e, s] = await Promise.all([
      host.call<BridgeReply<Environment>>("environment.get", {}),
      host.call<BridgeReply<{ sessions: Session[] }>>("session.list", {}),
    ]);
    const rows = s.data.sessions ?? [];
    setEnv(e.data);
    setSessions(rows);
    if (!initGame.current) {
      setGamePath(e.data.gamePath || "");
      initGame.current = true;
    }
    const previous = selectedRef.current;
    const next = preferred ?? previous;
    const valid = rows.some((row) => row.session === next) ? next : "";
    if (valid !== previous) clearSessionData();
    selectedRef.current = valid;
    setSelected(valid);
  }
  async function run<T>(
    method: string,
    params: object = {},
    refreshAfter = false,
  ): Promise<BridgeReply<T> | null> {
    setBusy(method);
    setError("");
    try {
      const reply = await host.call<BridgeReply<T>>(method, params);
      if (refreshAfter) {
        try {
          await refresh();
        } catch (e) {
          setError(`操作已完成，但刷新状态失败：${String(e)}`);
        }
      }
      return reply;
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      return null;
    } finally {
      setBusy("");
    }
  }
  async function show(
    method: string,
    params: object = {},
    refreshAfter = false,
  ) {
    const reply = await run<unknown>(method, params, refreshAfter);
    if (reply) setResult({ view, value: reply.data });
    return reply;
  }
  async function refreshWorkspaces() {
    const reply = await run<WorkspaceList>("workspace.list", {});
    if (reply) setWorkspaces(reply.data);
  }
  useEffect(() => {
    void host.followHostTheme(() => {});
    void refresh().catch((e) => setError(String(e)));
    void host
      .call<BridgeReply<WorkspaceList>>("workspace.list", {})
      .then((r) => setWorkspaces(r.data))
      .catch((e) => setError(String(e)));
    return () => host.dispose();
  }, []);
  async function openSession(
    levelPath: string,
    openWpf: boolean,
    confirm = true,
  ) {
    if (
      confirm &&
      !(await confirmDialog({
        title: openWpf ? "直接打开编辑器" : "直接打开后台会话",
        message: "此操作直接打开所选路径，编辑会修改该关卡。请确认已保留副本。",
        confirmLabel: "直接打开",
        danger: true,
      }))
    )
      return;
    const reply = await run<{ session: string }>("session.open", {
      levelPath,
      openWpf,
    });
    if (!reply) return;
    try {
      await refresh(reply.data.session || reply.session);
      setView("关卡");
    } catch (e) {
      setError(String(e));
    }
  }
  async function createCopy(open: boolean) {
    const reply = await run<{ levelPath: string; sourcePath: string }>(
      "workspace.create",
      {
        levelPath: path.trim(),
        ...(luaPath.trim() ? { luaPath: luaPath.trim() } : {}),
      },
    );
    if (!reply) return;
    setPath(reply.data.levelPath);
    setLuaPath("");
    setResult({ view: "会话", value: reply.data });
    await refreshWorkspaces();
    if (open) await openSession(reply.data.levelPath, false, false);
  }
  async function closeSession() {
    const target = current;
    if (
      !target ||
      !(await confirmDialog({
        title: "关闭会话",
        message: "请确认已在编辑器保存关卡；关闭会结束该会话。",
        confirmLabel: "关闭会话",
        danger: true,
      }))
    )
      return;
    if (currentRef.current?.session !== target.session) return;
    const reply = await run("session.close", { session: target.session });
    if (reply) {
      try {
        await refresh("");
      } catch (e) {
        setError(String(e));
      }
    }
  }
  async function previewRestore() {
    if (!current) return;
    setRestorePreview("");
    const reply = await show("backup.restore", {
      session: current.session,
      id: backupId,
      preview: true,
      expectedRevision: current.revision,
      requestId: crypto.randomUUID(),
    });
    if (reply)
      setRestorePreview(`${current.session}:${backupId}:${current.revision}`);
  }
  async function restoreBackup() {
    const target = current,
      id = backupId;
    if (
      !target ||
      restorePreview !== `${target.session}:${id}:${target.revision}`
    )
      return;
    if (
      !(await confirmDialog({
        title: "还原备份",
        message:
          "还原会替换当前关卡。请确认已查看预演结果并保存需要保留的草稿。",
        confirmLabel: "还原",
        danger: true,
      }))
    )
      return;
    if (
      currentRef.current?.session !== target.session ||
      currentRef.current?.revision !== target.revision
    ) {
      setError("会话或修订已变化，请重新预演。");
      return;
    }
    setRestorePreview("");
    await show(
      "backup.restore",
      {
        session: target.session,
        id,
        preview: false,
        expectedRevision: target.revision,
        requestId: crypto.randomUUID(),
      },
      true,
    );
  }
  async function pick(
    kind: "gil" | "directory",
    setter: (path: string) => void,
  ) {
    setError("");
    try {
      const value = await host.call<{ paths: string[] }>("pick_path", { kind });
      if (value.paths?.length) setter(value.paths[0]);
    } catch (e) {
      setError(String(e));
    }
  }
  const registered =
    current &&
    workspaces?.items.some(
      (w) => w.levelPath.toLowerCase() === current.levelPath.toLowerCase(),
    );
  const filter = workspaceFilter.trim().toLocaleLowerCase();
  const visibleWorkspaces =
    workspaces?.items.filter(
      (w) =>
        !filter ||
        w.levelId.toLocaleLowerCase().includes(filter) ||
        w.sourcePath.toLocaleLowerCase().includes(filter),
    ) ?? [];
  return (
    <main>
      <header>
        <div>
          <h1>千星沙箱</h1>
          <p>管理关卡副本、编辑会话与备份</p>
        </div>
        <button
          disabled={!!busy}
          onClick={() => void refresh().catch((e) => setError(String(e)))}
        >
          刷新状态
        </button>
      </header>
      {error && (
        <div className="error" role="alert">
          {error}
        </div>
      )}
      {busy && (
        <div className="notice" role="status">
          正在执行 {busy}…
        </div>
      )}
      <nav>
        {["会话", "关卡", "备份与校验", "数据与素材", "环境与资料"].map((x) => (
          <button
            key={x}
            className={view === x ? "active" : ""}
            aria-current={view === x ? "page" : undefined}
            disabled={!!busy}
            onClick={() => setView(x)}
          >
            {x}
          </button>
        ))}
      </nav>
      <div className={view === "数据与素材" ? "layout data-layout" : "layout"}>
        {view !== "数据与素材" && (
          <section className="panel">
            <div className="section-title">
              <div>
                <h2>工作会话</h2>
                <p>选择会话后编辑、校验和备份</p>
              </div>
              <span className="badge">{sessions.length} 个</span>
            </div>
            {!sessions.length ? (
              <div className="empty">当前没有运行中的会话</div>
            ) : (
              <div className="session-list">
                {sessions.map((s) => (
                  <button
                    className={
                      "session " + (selected === s.session ? "chosen" : "")
                    }
                    aria-pressed={selected === s.session}
                    disabled={!!busy}
                    key={s.session}
                    onClick={() => {
                      if (s.session !== selected) {
                        clearSessionData();
                        setSelected(s.session);
                      }
                    }}
                  >
                    <strong>{s.levelPath.split(/[\\/]/).pop()}</strong>
                    <small title={`修订 ${s.revision}`}>
                      {s.mode === "headless"
                        ? "后台"
                        : s.mode === "wpf"
                          ? "画布"
                          : s.mode}{" "}
                      · 修订 {s.revision.slice(0, 12)}
                      {s.revision.length > 12 ? "…" : ""}
                    </small>
                    <span>{s.levelPath}</span>
                  </button>
                ))}
              </div>
            )}
            {current && (
              <div className="actions">
                <button
                  disabled={!!busy}
                  onClick={() =>
                    void (async () => {
                      const r = await run<{ session: string }>(
                        "session.attach",
                        { session: current.session },
                      );
                      if (r) await refresh(r.data.session || current.session);
                    })().catch((e) => setError(String(e)))
                  }
                >
                  连接
                </button>
                <button
                  disabled={!!busy}
                  onClick={() =>
                    void openSession(current.levelPath, true, !registered)
                  }
                >
                  打开所选编辑器
                </button>
                <button disabled={!!busy} onClick={() => void closeSession()}>
                  关闭会话
                </button>
              </div>
            )}
          </section>
        )}
        <section className="panel content">
          {view === "会话" && (
            <>
              <h2>打开关卡</h2>
              <p>选择 GIL 文件，创建独立副本并在后台打开，即可开始编辑。</p>
              {env && (!env.editorReady || !env.dataReady) && (
                <div className="notice">
                  {!env.editorReady && (
                    <p>编辑器未就绪，请先准备或修复编辑器环境。</p>
                  )}
                  {!env.dataReady && (
                    <p>缺少可用的补充数据包，完整编辑需要先准备数据包。</p>
                  )}
                  <button onClick={() => setView("环境与资料")}>
                    前往环境设置
                  </button>
                </div>
              )}
              <label>
                关卡 GIL 路径
                <input
                  value={path}
                  onChange={(e) => {
                    setPath(e.target.value);
                    setLuaPath("");
                  }}
                  placeholder="C:\\…\\关卡.gil"
                />
              </label>
              <button
                disabled={!!busy}
                onClick={() =>
                  void pick("gil", (value) => {
                    setPath(value);
                    setLuaPath("");
                  })
                }
              >
                选择 GIL 文件
              </button>
              <label>
                独立 Lua 文件夹（可选）
                <input
                  value={luaPath}
                  onChange={(e) => setLuaPath(e.target.value)}
                  placeholder="选择需要一同复制的 Lua 文件夹"
                />
              </label>
              <button
                disabled={!!busy}
                onClick={() => void pick("directory", setLuaPath)}
              >
                选择 Lua 文件夹
              </button>
              <div className="actions">
                <button
                  className="primary"
                  disabled={!path.trim() || !!busy}
                  onClick={() => void createCopy(true)}
                >
                  创建副本并打开
                </button>
                <button
                  disabled={!path.trim() || !!busy}
                  onClick={() => void createCopy(false)}
                >
                  只创建副本
                </button>
                <button
                  disabled={!path.trim() || !!busy}
                  onClick={() => void openSession(path.trim(), false)}
                >
                  直接打开后台
                </button>
                <button
                  disabled={!path.trim() || !!busy}
                  onClick={() => void openSession(path.trim(), true)}
                >
                  直接打开编辑器
                </button>
              </div>
              {current && (
                <>
                  <div className="divider" />
                  <h3>当前会话</h3>
                  <p className="workspace-path">
                    {!workspaces
                      ? "副本列表尚未加载"
                      : registered
                        ? "已登记副本"
                        : "未登记副本"}
                    ：{current.levelPath}
                  </p>
                  {registered && (
                    <>
                      <h3>导出当前副本</h3>
                      <p>
                        请先保存编辑器中的草稿。导出会在所选目录新建子目录，包含已保存的关卡、注释、日志设置与
                        Lua，不写回来源。
                      </p>
                      <label>
                        导出目标目录
                        <input
                          value={destination}
                          onChange={(e) => setDestination(e.target.value)}
                        />
                      </label>
                      <button
                        disabled={!!busy}
                        onClick={() => void pick("directory", setDestination)}
                      >
                        选择目录
                      </button>
                      <div className="actions">
                        <button
                          disabled={!destination.trim() || !!busy}
                          onClick={() =>
                            void (async () => {
                              const reply = await run<{
                                levelPath: string;
                                files: number;
                              }>("workspace.export", {
                                levelPath: current.levelPath,
                                destination: destination.trim(),
                                expectedRevision: current.revision,
                              });
                              if (reply)
                                setExported({
                                  session: current.session,
                                  ...reply.data,
                                });
                            })()
                          }
                        >
                          导出已保存副本
                        </button>
                      </div>
                      {exported?.session === current.session && (
                        <div className="notice workspace-path" role="status">
                          上次导出成功，共 {exported.files} 个文件。关卡路径：
                          {exported.levelPath}
                        </div>
                      )}
                    </>
                  )}
                </>
              )}
              {result?.view === "会话" && (
                <ResultView
                  value={result.value}
                  onSelectBackup={(id) => {
                    setBackupId(id);
                    setRestorePreview("");
                  }}
                />
              )}
              <div className="divider" />
              <div className="section-title">
                <div>
                  <h3>工作副本</h3>
                  <p>从已登记副本继续工作。</p>
                </div>
                <button
                  disabled={!!busy}
                  onClick={() => void refreshWorkspaces()}
                >
                  刷新列表
                </button>
              </div>
              {workspaces && workspaces.skipped > 0 && (
                <p>有 {workspaces.skipped} 项无法读取，已跳过。</p>
              )}
              {!!workspaces?.items.length && (
                <label>
                  按来源或关卡编号筛选
                  <input
                    value={workspaceFilter}
                    onChange={(e) => setWorkspaceFilter(e.target.value)}
                    placeholder="输入来源路径或关卡编号"
                  />
                </label>
              )}
              {!workspaces?.items.length ? (
                <div className="empty">暂无已登记副本</div>
              ) : !visibleWorkspaces.length ? (
                <div className="empty">没有匹配的副本</div>
              ) : (
                <div
                  className="session-list workspace-list"
                  aria-label="工作副本列表"
                >
                  {visibleWorkspaces.map((w) => (
                    <div className="workspace-row" key={w.levelPath}>
                      <strong>{w.levelPath.split(/[\\/]/).pop()}</strong>
                      <small>
                        {w.levelId} ·{" "}
                        {w.modifiedAt
                          ? new Date(w.modifiedAt).toLocaleString()
                          : "—"}{" "}
                        · {w.hasLua ? "含 Lua" : "无 Lua"}
                      </small>
                      <span>{w.levelPath}</span>
                      <small>来源：{w.sourcePath}</small>
                      <div className="actions">
                        <button
                          disabled={!!busy}
                          onClick={() => {
                            setPath(w.levelPath);
                            setLuaPath("");
                          }}
                        >
                          选择路径
                        </button>
                        <button
                          disabled={!!busy}
                          onClick={() =>
                            void openSession(w.levelPath, false, false)
                          }
                        >
                          后台打开
                        </button>
                      </div>
                    </div>
                  ))}
                </div>
              )}
              <div className="divider" />
              <h3>在线编辑器</h3>
              <p>请先自行启动游戏并进入关卡，再连接正在运行的游戏。</p>
              <button
                disabled={!!busy}
                onClick={() => void show("online.start", {}, true)}
              >
                连接在线编辑器
              </button>
            </>
          )}
          {current && (
            <div hidden={view !== "关卡"}>
              <LevelWorkbench
                key={current.session}
                current={current}
                busy={!!busy}
                run={run}
              />
            </div>
          )}
          {view === "关卡" && !current && (
            <>
              <h2>关卡</h2>
              <div className="empty">选择或打开一个会话后开始编辑</div>
            </>
          )}
          {view === "备份与校验" && (
            <>
              <h2>备份与校验</h2>
              <p>针对所选会话检查已保存的关卡，或管理独立备份。</p>
              <div className="actions">
                <button
                  disabled={!current || !!busy}
                  onClick={() =>
                    current &&
                    void show("validation.run", { session: current.session })
                  }
                >
                  运行校验
                </button>
                <button
                  disabled={!current || !!busy}
                  onClick={() =>
                    current &&
                    void show("backup.list", { session: current.session })
                  }
                >
                  查看备份
                </button>
              </div>
              <label>
                备份名称（可选）
                <input
                  value={backupLabel}
                  onChange={(e) => setBackupLabel(e.target.value)}
                  placeholder="手动备份"
                />
              </label>
              <div className="actions">
                <button
                  disabled={!current || !!busy}
                  onClick={() =>
                    current &&
                    void show(
                      "backup.create",
                      {
                        session: current.session,
                        ...(backupLabel.trim()
                          ? { label: backupLabel.trim() }
                          : {}),
                      },
                      true,
                    )
                  }
                >
                  创建备份
                </button>
              </div>
              <p className="workspace-path">
                已选择备份：{backupId || "请从备份列表选择"}
              </p>
              <div className="actions">
                <button
                  disabled={!current || !backupId || !!busy}
                  onClick={() => void previewRestore()}
                >
                  预览还原
                </button>
                <button
                  disabled={
                    !current ||
                    !backupId ||
                    !!busy ||
                    restorePreview !==
                      `${selected}:${backupId}:${current?.revision}`
                  }
                  onClick={() => void restoreBackup()}
                >
                  还原备份
                </button>
              </div>
            </>
          )}
          {view === "数据与素材" && <DataWorkbench />}
          {view === "环境与资料" && (
            <>
              <h2>运行环境</h2>
              <p>选择游戏目录并准备环境。完整编辑需要已校验的补充包。</p>
              <div className="facts">
                <div>
                  <span>编辑器</span>
                  <strong>{env?.editorReady ? "已就绪" : "未就绪"}</strong>
                </div>
                <div>
                  <span>版本</span>
                  <strong>{env?.editorVersion || "—"}</strong>
                </div>
                <div>
                  <span>补充数据</span>
                  <strong>{env?.dataReady ? "已就绪" : "未就绪"}</strong>
                </div>
                <div>
                  <span>数据目录</span>
                  <strong>{env?.home || "—"}</strong>
                </div>
              </div>
              {env?.message && <p>{env.message}</p>}
              <label>
                游戏路径
                <input
                  value={gamePath}
                  onChange={(e) => setGamePath(e.target.value)}
                  placeholder="选择或输入游戏安装目录"
                />
              </label>
              <button
                disabled={!!busy}
                onClick={() => void pick("directory", setGamePath)}
              >
                选择游戏目录
              </button>
              <label>
                版本数据包路径（可选）
                <input
                  value={dataPack}
                  onChange={(e) => setDataPack(e.target.value)}
                  placeholder="pack 目录或 prepare-version.ps1 生成的整套根目录"
                />
              </label>
              <p>
                可选择已有 pack 目录，或 prepare-version.ps1 生成的整套根目录。
              </p>
              <div className="actions">
                <button
                  disabled={!!busy}
                  onClick={() => void pick("directory", setDataPack)}
                >
                  选择数据包目录
                </button>
                <button
                  disabled={!gamePath.trim() || !!busy}
                  onClick={() =>
                    void show(
                      "environment.setup",
                      dataPack.trim()
                        ? {
                            gamePath: gamePath.trim(),
                            dataPack: dataPack.trim(),
                          }
                        : { gamePath: gamePath.trim() },
                      true,
                    )
                  }
                >
                  准备环境
                </button>
              </div>
            </>
          )}
          {view !== "数据与素材" &&
            view !== "关卡" &&
            view !== "会话" &&
            result !== null &&
            result.view === view && (
              <ResultView
                value={result.value}
                onSelectBackup={(id) => {
                  setBackupId(id);
                  setRestorePreview("");
                }}
              />
            )}
        </section>
      </div>
    </main>
  );
}
createRoot(document.getElementById("root")!).render(<App />);
