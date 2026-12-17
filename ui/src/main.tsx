import React, { useEffect, useState } from "react";
import { createRoot } from "react-dom/client";
import {
  host,
  type Session,
  type BridgeReply,
  type Environment,
} from "./api.ts";
import "@wonderland/ui/plugin.css";
import "./style.css";
import { ResultView } from "./ResultView.tsx";
import { confirmDialog } from "@wonderland/ui";
function App() {
  const [env, setEnv] = useState<Environment | null>(null),
    [sessions, setSessions] = useState<Session[]>([]),
    [selected, setSelected] = useState(""),
    [path, setPath] = useState(""),
    [gamePath, setGamePath] = useState(""),
    [dataPack, setDataPack] = useState(""),
    [view, setView] = useState("会话"),
    [result, setResult] = useState<any>(null),
    [busy, setBusy] = useState(""),
    [error, setError] = useState(""),
    [backupId, setBackupId] = useState(""),
    [query, setQuery] = useState(""),
    [assetType, setAssetType] = useState(""),
    [family, setFamily] = useState(""),
    [graphId, setGraphId] = useState(""),
    [nodeId, setNodeId] = useState(""),
    [restorePreview, setRestorePreview] = useState("");
  const current = sessions.find((x) => x.session === selected);
  async function call(method: string, params: object = {}) {
    setBusy(method);
    setError("");
    try {
      const reply = await host.call<BridgeReply<any>>(method, params);
      setResult(reply.data);
      return reply.data;
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      return null;
    } finally {
      setBusy("");
    }
  }
  function clearSessionData() {
    setResult(null);
    setBackupId("");
    setRestorePreview("");
    setFamily("");
    setGraphId("");
    setNodeId("");
  }
  async function refresh(preferred?: string) {
    const [e, s] = await Promise.all([
      host.call<BridgeReply<any>>("environment.get", {}),
      host.call<BridgeReply<any>>("session.list", {}),
    ]);
    const rows: Session[] = s.data.sessions ?? [];
    setEnv(e.data);
    setSessions(rows);
    const next = preferred ?? selected;
    if (next && !rows.some((row) => row.session === next)) {
      setSelected("");
      clearSessionData();
    } else if (preferred !== undefined) {
      if (preferred !== selected) clearSessionData();
      setSelected(preferred);
    }
  }
  useEffect(() => {
    void host.followHostTheme(() => {});
    void refresh().catch((e) => setError(String(e)));
    return () => host.dispose();
  }, []);
  async function action(method: string, params: object = {}) {
    const value = await call(method, params);
    if (value !== null) {
      if (method === "workspace.create" && value.levelPath)
        setPath(value.levelPath);
      const preferred =
        method === "session.close"
          ? ""
          : (method === "session.open" || method === "session.attach") &&
              value.session
            ? value.session
            : undefined;
      setBusy("refresh");
      try {
        await refresh(preferred);
      } catch (e) {
        setError(String(e));
      } finally {
        setBusy("");
      }
    }
  }
  async function openLevel(openWpf: boolean) {
    if (
      await confirmDialog({
        title: "打开关卡",
        message:
          "编辑器会修改所选 GIL。建议先创建工作副本；确认直接打开当前路径？",
        confirmLabel: "打开关卡",
      })
    )
      await action("session.open", { levelPath: path, openWpf });
  }
  async function closeSession() {
    if (
      await confirmDialog({
        title: "关闭会话",
        message: "请确认已在编辑器保存关卡；关闭会结束该会话。",
        confirmLabel: "关闭会话",
        danger: true,
      })
    )
      await action("session.close", { session: selected });
  }
  async function previewRestore() {
    if (!current) return;
    setRestorePreview("");
    const value = await call("backup.restore", {
      session: selected,
      id: backupId,
      preview: true,
      expectedRevision: current.revision,
      requestId: crypto.randomUUID(),
    });
    if (value !== null)
      setRestorePreview(`${selected}:${backupId}:${current.revision}`);
  }
  async function restoreBackup() {
    if (
      current &&
      restorePreview === `${selected}:${backupId}:${current.revision}` &&
      (await confirmDialog({
        title: "还原备份",
        message: "还原会替换当前关卡，是否继续？",
        confirmLabel: "还原",
        danger: true,
      }))
    ) {
      setRestorePreview("");
      await action("backup.restore", {
        session: selected,
        id: backupId,
        preview: false,
        expectedRevision: current.revision,
        requestId: crypto.randomUUID(),
      });
    }
  }
  async function pick(
    kind: "gil" | "directory",
    setter: (path: string) => void,
  ) {
    setError("");
    try {
      const value = await host.call<{
        paths: string[];
      }>("pick_path", { kind });
      if (value.paths?.length) setter(value.paths[0]);
    } catch (e) {
      setError(String(e));
    }
  }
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
        {["会话", "关卡", "备份与校验", "环境与资料"].map((x) => (
          <button
            className={view === x ? "active" : ""}
            aria-current={view === x ? "page" : undefined}
            disabled={!!busy}
            onClick={() => {
              setView(x);
              setResult(null);
            }}
            key={x}
          >
            {x}
          </button>
        ))}
      </nav>
      <div className="layout">
        <section className="panel">
          <div className="section-title">
            <div>
              <h2>工作会话</h2>
              <p>选择会话后查看图、校验和备份</p>
            </div>
            <span className="badge">{sessions.length} 个</span>
          </div>
          {sessions.length === 0 ? (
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
                  <small>
                    {s.mode} · 修订 {s.revision}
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
                  void action("session.attach", { session: selected })
                }
              >
                连接
              </button>
              <button
                disabled={!!busy}
                onClick={() =>
                  void action("session.open", {
                    levelPath: current.levelPath,
                    openWpf: true,
                  })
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
        <section className="panel content">
          {view === "会话" && (
            <>
              <h2>打开关卡</h2>
              <p>输入关卡 GIL 的完整路径，创建工作副本后启动编辑器。</p>
              <label>
                关卡路径
                <input
                  value={path}
                  onChange={(e) => setPath(e.target.value)}
                  placeholder="C:\\…\\level.gil"
                />
              </label>
              <button onClick={() => void pick("gil", setPath)}>
                选择 GIL 文件
              </button>
              <div className="actions">
                <button
                  disabled={!path || !!busy}
                  onClick={() =>
                    void action("workspace.create", { levelPath: path })
                  }
                >
                  创建副本
                </button>
                <button
                  className="primary"
                  disabled={!path || !!busy}
                  onClick={() => void openLevel(true)}
                >
                  打开编辑器
                </button>
                <button
                  disabled={!path || !!busy}
                  onClick={() => void openLevel(false)}
                >
                  启动后台会话
                </button>
              </div>
              <div className="divider" />
              <h3>在线编辑器</h3>
              <p>请先自行启动游戏并进入关卡，再连接正在运行的游戏。</p>
              <button
                disabled={!!busy}
                onClick={() => void action("online.start")}
              >
                连接在线编辑器
              </button>
            </>
          )}
          {view === "关卡" && (
            <>
              <h2>关卡资料</h2>
              <p>查看当前会话中的图和诊断信息，或查询已安装的版本资料。</p>
              <label>
                资源类型
                <select
                  value={assetType}
                  onChange={(e) => setAssetType(e.target.value)}
                >
                  <option value="">全部</option>
                  <option value="sfx">音效</option>
                  <option value="music">音乐</option>
                  <option value="image">图片</option>
                  <option value="icon">图标</option>
                  <option value="effect">特效</option>
                  <option value="object">对象</option>
                  <option value="node_definition">节点</option>
                </select>
              </label>
              <label>
                搜索资料
                <input
                  value={query}
                  onChange={(e) => setQuery(e.target.value)}
                  placeholder="名称或编号"
                />
              </label>
              <button
                disabled={!!busy}
                onClick={() =>
                  void action("assets.search", {
                    ...(assetType ? { type: assetType } : {}),
                    ...(query ? { query } : {}),
                    limit: 50,
                  })
                }
              >
                搜索资料
              </button>
              <div className="actions">
                <button
                  disabled={!current || !!busy}
                  onClick={() =>
                    void action("graph.list", { session: selected })
                  }
                >
                  查看图列表
                </button>
                <button
                  disabled={!current || !!busy}
                  onClick={() =>
                    void action("diagnostics.logs", { session: selected })
                  }
                >
                  查看日志
                </button>
              </div>
              <h3>打开或定位节点图</h3>
              <p>需要所选会话的编辑器窗口处于打开状态。</p>
              <div className="facts">
                <label>
                  图类型编号
                  <input
                    value={family}
                    onChange={(e) => setFamily(e.target.value)}
                    inputMode="numeric"
                  />
                </label>
                <label>
                  图编号
                  <input
                    value={graphId}
                    onChange={(e) => setGraphId(e.target.value)}
                    inputMode="numeric"
                  />
                </label>
              </div>
              <label>
                节点编号（定位时填写）
                <input
                  value={nodeId}
                  onChange={(e) => setNodeId(e.target.value)}
                  inputMode="numeric"
                />
              </label>
              <div className="actions">
                <button
                  disabled={!current || !family || !graphId || !!busy}
                  onClick={() =>
                    current &&
                    void action("editor.invoke", {
                      session: current.session,
                      operation: "ui.open",
                      arguments: { family, id: graphId },
                      requestId: crypto.randomUUID(),
                      expectedRevision: current.revision,
                    })
                  }
                >
                  在编辑器打开图
                </button>
                <button
                  disabled={
                    !current || !family || !graphId || !nodeId || !!busy
                  }
                  onClick={() =>
                    current &&
                    void action("editor.invoke", {
                      session: current.session,
                      operation: "ui.locate",
                      arguments: { family, id: graphId, nodeId },
                      requestId: crypto.randomUUID(),
                      expectedRevision: current.revision,
                    })
                  }
                >
                  定位节点
                </button>
              </div>
            </>
          )}
          {view === "备份与校验" && (
            <>
              <h2>备份与校验</h2>
              <p>针对所选会话检查关卡，或管理独立备份。</p>
              <div className="actions">
                <button
                  disabled={!current || !!busy}
                  onClick={() =>
                    void action("validation.run", { session: selected })
                  }
                >
                  运行校验
                </button>
                <button
                  disabled={!current || !!busy}
                  onClick={() =>
                    void action("backup.list", { session: selected })
                  }
                >
                  查看备份
                </button>
                <button
                  disabled={!current || !!busy}
                  onClick={() =>
                    void action("backup.create", { session: selected })
                  }
                >
                  创建备份
                </button>
              </div>
              <label>
                备份 ID
                <input
                  value={backupId}
                  onChange={(e) => {
                    setBackupId(e.target.value);
                    setRestorePreview("");
                  }}
                  placeholder="从备份列表中选择 ID"
                />
              </label>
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
          {view === "环境与资料" && (
            <>
              <h2>运行环境</h2>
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
                  <span>资料</span>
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
              <button onClick={() => void pick("directory", setGamePath)}>
                选择游戏目录
              </button>
              <label>
                版本数据包路径（可选）
                <input
                  value={dataPack}
                  onChange={(e) => setDataPack(e.target.value)}
                  placeholder="包含 manifest.json 的目录"
                />
              </label>
              <button onClick={() => void pick("directory", setDataPack)}>
                选择数据包目录
              </button>{" "}
              <button
                disabled={!gamePath || !!busy}
                onClick={() =>
                  void action(
                    "environment.setup",
                    dataPack ? { gamePath, dataPack } : { gamePath },
                  )
                }
              >
                准备环境
              </button>
            </>
          )}
          {result !== null && (
            <ResultView
              value={result}
              onSelectBackup={(id) => {
                setBackupId(id);
                setRestorePreview("");
              }}
              onSelectGraph={(f, id) => {
                setFamily(f);
                setGraphId(id);
              }}
            />
          )}
        </section>
      </div>
    </main>
  );
}
createRoot(document.getElementById("root")!).render(<App />);
