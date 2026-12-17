import React, { useEffect, useRef, useState } from "react";
import { host, type BridgeReply, type Session } from "./api.ts";
import "./level.css";

type Run = <T>(
  method: string,
  params: object,
  refresh?: boolean,
) => Promise<BridgeReply<T> | null>;
type Graph = {
  family: string;
  id: string;
  name: string;
  kind: "ordinary" | "compound";
};
type Node = {
  id: string;
  position?: { x: number; y: number };
  definition?: unknown[];
  pins?: unknown[];
};
type Detail = {
  name: string;
  family: string;
  id: string;
  items: Node[];
  total: number;
  edges: unknown[];
  variables: unknown[];
};
type Key = { domain: string; kind: string; subtype: string; id: string };
type Resource = { key: Key };
type ResourceRef = { from: Key; to: Key; field: string };
type SignalRef = {
  family: string;
  id: string;
  graphName: string;
  nodeId: string;
  role: string;
};
type Tx = {
  committed: boolean;
  candidateRevision?: string;
  results?: unknown[];
};
type Plan = {
  session: string;
  revision: string;
  operation: "graph.create" | "graph.rename";
  args: Record<string, string>;
  candidate: string;
  signature: string;
};
const graphKey = (g: Pick<Graph, "family" | "id">) => `${g.family}/${g.id}`;
const keyText = (k: Key) => `${k.domain}/${k.kind}/${k.subtype}/${k.id}`;
const pageSize = 30;

function PagedList<T>({
  items,
  page,
  onPage,
  render,
}: {
  items: T[] | null;
  page: number;
  onPage: (page: number) => void;
  render: (item: T, index: number) => React.ReactNode;
}) {
  if (items === null) return <p>尚未读取。</p>;
  if (!items.length) return <p>没有匹配结果。</p>;
  const pages = Math.ceil(items.length / pageSize);
  const active = Math.min(page, pages - 1);
  return (
    <>
      <p>
        匹配 {items.length} 条 · 第 {active + 1} / {pages} 页
      </p>
      <div className="level-reference-list">
        {items
          .slice(active * pageSize, (active + 1) * pageSize)
          .map((item, i) => render(item, active * pageSize + i))}
      </div>
      <div className="level-pagination">
        <button disabled={active === 0} onClick={() => onPage(active - 1)}>
          上一页
        </button>
        <button
          disabled={active + 1 >= pages}
          onClick={() => onPage(active + 1)}
        >
          下一页
        </button>
      </div>
    </>
  );
}

export function LevelWorkbench({
  current,
  busy,
  run,
}: {
  current: Session;
  busy: boolean;
  run: Run;
}) {
  const latest = useRef(current);
  latest.current = current;
  const runRef = useRef(run);
  runRef.current = run;
  const generation = useRef(0),
    selection = useRef(0),
    refsGeneration = useRef(0);
  const [graphs, setGraphs] = useState<Graph[] | null>(null),
    [filter, setFilter] = useState(""),
    [kind, setKind] = useState("all");
  const [selected, setSelected] = useState<Graph | null>(null),
    [detail, setDetail] = useState<Detail | null>(null);
  const [tab, setTab] = useState<"graphs" | "references" | "logs">("graphs");
  const [operation, setOperation] = useState<"create" | "rename">("create"),
    [family, setFamily] = useState("20000"),
    [folder, setFolder] = useState("1"),
    [name, setName] = useState("");
  const [plan, setPlan] = useState<Plan | null>(null),
    [confirmed, setConfirmed] = useState(false),
    [message, setMessage] = useState("");
  const [directory, setDirectory] = useState(""),
    [filename, setFilename] = useState(""),
    [format, setFormat] = useState("json"),
    [localBusy, setLocalBusy] = useState(false);
  const [signals, setSignals] = useState<
      { name: string; revision: string }[] | null
    >(null),
    [resources, setResources] = useState<Resource[] | null>(null),
    [refFilter, setRefFilter] = useState("");
  const [signalPage, setSignalPage] = useState(0),
    [resourcePage, setResourcePage] = useState(0);
  const [signalRefs, setSignalRefs] = useState<{
      name: string;
      references: SignalRef[];
    } | null>(null),
    [resourceRefs, setResourceRefs] = useState<{
      key: Key;
      items: ResourceRef[];
      indexed?: string[];
    } | null>(null),
    [logs, setLogs] = useState<{ name: string; text: string }[] | null>(null);
  const disabled = busy || localBusy,
    wpf = current.mode === "wpf";
  const matchingGraphs = graphs?.filter(
    (g) =>
      (kind === "all" || g.kind === kind) &&
      `${g.name} ${g.family} ${g.id}`
        .toLowerCase()
        .includes(filter.toLowerCase()),
  );
  const matchingSignals =
    signals?.filter((x) =>
      x.name.toLowerCase().includes(refFilter.toLowerCase()),
    ) ?? null;
  const matchingResources =
    resources?.filter((x) => keyText(x.key).includes(refFilter)) ?? null;
  const formSignature = JSON.stringify([
    operation,
    family,
    folder,
    name,
    selected?.kind,
    selected?.family,
    selected?.id,
  ]);
  const liveForm = useRef(formSignature);
  liveForm.current = formSignature;
  const alive = useRef(true);
  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);
  const same = (s: Session) =>
    alive.current &&
    latest.current.session === s.session &&
    latest.current.revision === s.revision;
  async function list(s: Session) {
    const n = ++generation.current;
    const r = await runRef.current<{ graphs: Graph[] }>("graph.list", {
      session: s.session,
      includeCompound: true,
      expectedRevision: s.revision,
    });
    if (
      n === generation.current &&
      same(s) &&
      r &&
      (!r.revision || r.revision === s.revision)
    )
      setGraphs(r.data.graphs);
  }
  useEffect(() => {
    setGraphs(null);
    setSelected(null);
    setDetail(null);
    setPlan(null);
    setConfirmed(false);
    setSignals(null);
    setResources(null);
    setSignalPage(0);
    setResourcePage(0);
    setSignalRefs(null);
    setResourceRefs(null);
    setLogs(null);
    selection.current++;
    refsGeneration.current++;
    void list(current);
    return () => {
      generation.current++;
      selection.current++;
      refsGeneration.current++;
    };
  }, [current.session, current.revision]);
  useEffect(() => {
    setPlan(null);
    setConfirmed(false);
  }, [operation, family, folder, name, selected, current.mode]);
  async function choose(g: Graph) {
    setSelected(g);
    setDetail(null);
    const n = ++selection.current;
    const s = latest.current;
    const r = await runRef.current<Detail>("graph.get", {
      session: s.session,
      family: g.family,
      id: g.id,
      expectedRevision: s.revision,
    });
    if (
      n === selection.current &&
      same(s) &&
      r &&
      (!r.revision || r.revision === s.revision)
    )
      setDetail(r.data);
  }
  async function invoke(action: string, args: object, refresh = false) {
    const s = latest.current;
    const r = await runRef.current<{
      saved?: boolean;
      detail?: string;
      path?: string;
      destination?: string;
    }>(
      "editor.invoke",
      {
        session: s.session,
        operation: action,
        arguments: args,
        expectedRevision: s.revision,
        requestId: crypto.randomUUID(),
      },
      refresh,
    );
    if (r && alive.current && latest.current.session === s.session) {
      if (action === "graph.save") {
        setMessage(
          r.data.saved === true
            ? "画布已保存并核验。"
            : `尚未确认保存，请复核。${r.data.detail || ""}`,
        );
      } else if (action === "graph.export") {
        const path = r.data.path || r.data.destination;
        setMessage(
          path ? `已导出：${path}` : "导出已返回，但未提供目标路径，请复核。",
        );
      } else if (same(s)) {
        const labels: Record<string, string> = {
          "ui.open": "已在 WPF 打开图。",
          "ui.locate": "已在 WPF 定位节点。",
          "graph.layout": "已整理画布布局。",
          "graph.undo": "已执行撤销。",
          "graph.redo": "已执行重做。",
        };
        setMessage(labels[action] || "操作已完成。");
      }
    }
    return r;
  }
  async function preview() {
    if (
      latest.current.mode === "wpf" ||
      !name.trim() ||
      (operation === "rename" && (!selected || selected.kind !== "ordinary"))
    )
      return;
    const s = latest.current,
      signature = liveForm.current;
    const args: Record<string, string> =
      operation === "create"
        ? { family, folderId: folder, name: name.trim() }
        : { family: selected!.family, id: selected!.id, name: name.trim() };
    const op = operation === "create" ? "graph.create" : "graph.rename";
    setPlan(null);
    setConfirmed(false);
    setMessage("");
    const r = await runRef.current<Tx>("editor.transaction", {
      session: s.session,
      changes: [{ operation: op, arguments: args }],
      requestId: crypto.randomUUID(),
      expectedRevision: s.revision,
      preview: true,
    });
    if (
      same(s) &&
      latest.current.mode !== "wpf" &&
      liveForm.current === signature &&
      r &&
      r.data.committed === false &&
      r.data.candidateRevision
    )
      setPlan({
        session: s.session,
        revision: s.revision,
        operation: op,
        args,
        candidate: r.data.candidateRevision,
        signature,
      });
    else if (same(s) && r) setMessage("预演未返回可验证的候选修订，不能提交。");
  }
  async function commit() {
    const p = plan;
    if (
      !p ||
      !alive.current ||
      latest.current.mode === "wpf" ||
      !confirmed ||
      p.signature !== liveForm.current ||
      p.session !== latest.current.session ||
      p.revision !== latest.current.revision
    )
      return;
    setPlan(null);
    setConfirmed(false);
    setMessage("");
    const b = await runRef.current<{ id?: string; revision?: string }>(
      "backup.create",
      {
        session: p.session,
        label: `关卡图${p.operation === "graph.create" ? "新建" : "改名"}前`,
        expectedRevision: p.revision,
        requestId: crypto.randomUUID(),
      },
    );
    if (
      !b ||
      !alive.current ||
      latest.current.mode === "wpf" ||
      !b.data.id ||
      liveForm.current !== p.signature ||
      latest.current.session !== p.session ||
      latest.current.revision !== p.revision ||
      (b.revision && b.revision !== p.revision) ||
      (b.data.revision && b.data.revision !== p.revision)
    ) {
      if (alive.current && latest.current.session === p.session)
        setMessage(
          `备份未确认、参数或修订已变化，未提交；请重新预演。${b?.data.id ? ` 备份 ID：${b.data.id}。` : ""}`,
        );
      return;
    }
    const r = await runRef.current<Tx>(
      "editor.transaction",
      {
        session: p.session,
        changes: [{ operation: p.operation, arguments: p.args }],
        requestId: crypto.randomUUID(),
        expectedRevision: p.revision,
        preview: false,
      },
      true,
    );
    if (!alive.current || latest.current.session !== p.session) return;
    if (r?.data.committed) {
      setSelected(null);
      setDetail(null);
      setMessage(
        r.revision === p.candidate
          ? `已提交，备份 ID：${b.data.id}。`
          : `已提交，但结果修订与预演不一致或未返回，请复核并刷新。备份 ID：${b.data.id}。`,
      );
    } else setMessage(`未确认提交，请复核。备份 ID：${b.data.id}。`);
  }
  async function pick() {
    setLocalBusy(true);
    setMessage("");
    try {
      const r = await host.call<{ paths: string[] }>("pick_path", {
        kind: "directory",
      });
      if (r.paths?.[0]) setDirectory(r.paths[0]);
    } catch (e) {
      setMessage(`选择目录失败：${String(e)}`);
    } finally {
      setLocalBusy(false);
    }
  }
  const filenameValid =
    !!filename.trim() &&
    !/[<>:"/\\|?*\x00-\x1f]/.test(filename) &&
    !/[. ]$/.test(filename) &&
    !/^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\.|$)/i.test(filename);
  async function exportGraph() {
    if (!selected || !directory || !filenameValid) return;
    const dest = `${directory.replace(/[\\/]+$/, "")}\\${filename.trim()}.${format}`;
    await invoke("graph.export", {
      family: selected.family,
      id: selected.id,
      destination: dest,
    });
  }
  async function loadRefs() {
    const s = latest.current,
      n = ++refsGeneration.current;
    setSignals(null);
    setResources(null);
    setSignalPage(0);
    setResourcePage(0);
    setSignalRefs(null);
    setResourceRefs(null);
    const a = await runRef.current<{
      items: { name: string; revision: string }[];
    }>("signal.list", { session: s.session, expectedRevision: s.revision });
    if (
      same(s) &&
      n === refsGeneration.current &&
      a &&
      (!a.revision || a.revision === s.revision)
    )
      setSignals(a.data.items);
    else return;
    const b = await runRef.current<{ items: Resource[] }>("resource.list", {
      session: s.session,
      expectedRevision: s.revision,
    });
    if (
      same(s) &&
      n === refsGeneration.current &&
      b &&
      (!b.revision || b.revision === s.revision)
    )
      setResources(b.data.items);
  }
  async function signal(name: string) {
    const s = latest.current,
      n = ++refsGeneration.current;
    setSignalRefs(null);
    const r = await runRef.current<{ name: string; references: SignalRef[] }>(
      "signal.references",
      { session: s.session, name, expectedRevision: s.revision },
    );
    if (
      same(s) &&
      n === refsGeneration.current &&
      r &&
      (!r.revision || r.revision === s.revision)
    )
      setSignalRefs(r.data);
  }
  async function resource(key: Key) {
    const s = latest.current,
      n = ++refsGeneration.current;
    setResourceRefs(null);
    const r = await runRef.current<{
      items: ResourceRef[];
      indexed?: string[];
    }>("resource.references", {
      session: s.session,
      key,
      direction: "both",
      expectedRevision: s.revision,
    });
    if (
      same(s) &&
      n === refsGeneration.current &&
      r &&
      (!r.revision || r.revision === s.revision)
    )
      setResourceRefs({ key, ...r.data });
  }
  async function locate(ref: { family: string; id: string; nodeId: string }) {
    await invoke("ui.locate", {
      family: ref.family,
      id: ref.id,
      nodeId: ref.nodeId,
    });
  }
  return (
    <div className="level-workbench">
      <h2>关卡工作台</h2>
      <p>
        当前：{wpf ? "WPF 画布已连接" : "后台会话"} · 磁盘修订{" "}
        <code title={current.revision}>{current.revision.slice(0, 12)}</code>
      </p>
      <p>
        目录和节点来自磁盘关卡；WPF 的布局、撤销和重做作用于画布草稿，需在 WPF
        保存后才反映到磁盘。后台事务直接修改磁盘，请先保存或放弃画布草稿。
      </p>
      <div className="actions">
        {(
          [
            ["graphs", "节点图"],
            ["references", "信号与资源引用"],
            ["logs", "诊断日志"],
          ] as const
        ).map(([id, label]) => (
          <button
            key={id}
            className={tab === id ? "active" : ""}
            aria-pressed={tab === id}
            onClick={() => setTab(id)}
          >
            {label}
          </button>
        ))}
      </div>
      {message && (
        <p className="notice" role="status">
          {message}
        </p>
      )}
      {tab === "graphs" && (
        <>
          <div className="level-columns">
            <section>
              <h3>磁盘图目录</h3>
              <div className="level-filters">
                <label>
                  筛选名称、图族或 ID
                  <input
                    value={filter}
                    onChange={(e) => setFilter(e.target.value)}
                  />
                </label>
                <label>
                  范围
                  <select
                    value={kind}
                    onChange={(e) => setKind(e.target.value)}
                  >
                    <option value="all">全部</option>
                    <option value="ordinary">普通图</option>
                    <option value="compound">复合图</option>
                  </select>
                </label>
              </div>
              <button
                disabled={disabled}
                onClick={() => void list(latest.current)}
              >
                刷新目录
              </button>
              <div className="level-list">
                {graphs === null ? (
                  <p>目录尚未加载。</p>
                ) : !matchingGraphs?.length ? (
                  <p>没有匹配的图。</p>
                ) : (
                  matchingGraphs.map((g) => (
                    <button
                      className={
                        selected && graphKey(selected) === graphKey(g)
                          ? "selected"
                          : ""
                      }
                      key={`${g.kind}/${graphKey(g)}`}
                      disabled={disabled}
                      onClick={() => void choose(g)}
                    >
                      <strong>{g.name || "未命名"}</strong>
                      <small>
                        {g.kind === "ordinary" ? "普通" : "复合"} · 图族{" "}
                        {g.family} · ID {g.id}
                      </small>
                    </button>
                  ))
                )}
              </div>
            </section>
            <section>
              <h3>图详情（磁盘）</h3>
              {!selected ? (
                <p>选择图查看节点。</p>
              ) : (
                <>
                  <p>
                    {selected.name || "未命名"} ·{" "}
                    {selected.kind === "ordinary" ? "普通图" : "复合图"} ·{" "}
                    {graphKey(selected)}
                  </p>
                  {detail ? (
                    <>
                      <p>
                        {detail.total} 个节点 · {detail.edges?.length ?? 0} 条边
                        · {detail.variables?.length ?? 0} 个变量
                      </p>
                      <div className="level-nodes">
                        {!detail.items.length && <p>此图没有节点。</p>}
                        {detail.items.map((n, i) => (
                          <div key={`${n.id}/${i}`}>
                            <span>
                              节点 {n.id}{" "}
                              {n.position &&
                                `· (${n.position.x}, ${n.position.y})`}{" "}
                              · {n.pins?.length ?? 0} 个引脚
                            </span>
                            <button
                              disabled={disabled || !wpf}
                              onClick={() =>
                                void locate({
                                  family: selected.family,
                                  id: selected.id,
                                  nodeId: n.id,
                                })
                              }
                            >
                              WPF 定位
                            </button>
                            <details>
                              <summary>原始定义</summary>
                              <pre>{JSON.stringify(n.definition, null, 2)}</pre>
                            </details>
                          </div>
                        ))}
                      </div>
                    </>
                  ) : (
                    <p>尚未取得图详情，请重新选择。</p>
                  )}
                  <div className="actions">
                    <button
                      disabled={disabled || !wpf}
                      onClick={() =>
                        void invoke("ui.open", {
                          family: selected.family,
                          id: selected.id,
                        })
                      }
                    >
                      在 WPF 打开
                    </button>
                    {(
                      [
                        ["graph.layout", "整理布局"],
                        ["graph.undo", "撤销"],
                        ["graph.redo", "重做"],
                        ["graph.save", "保存到磁盘"],
                      ] as const
                    ).map(([op, label]) => (
                      <button
                        key={op}
                        disabled={disabled || !wpf}
                        onClick={() =>
                          void invoke(
                            op,
                            { family: selected.family, id: selected.id },
                            op === "graph.save",
                          )
                        }
                      >
                        {label}
                      </button>
                    ))}
                  </div>
                  {!wpf && <p>连接 WPF 后可打开、定位及操作画布。</p>}
                  <details>
                    <summary>导出图</summary>
                    <p>
                      JSON / GIA 从磁盘导出；PNG 从 WPF
                      画布导出。目标必须是新文件，已有文件会被拒绝。
                    </p>
                    <label>
                      已有目录
                      <input
                        readOnly
                        value={directory}
                        placeholder="请选择目录"
                      />
                    </label>
                    <button disabled={disabled} onClick={() => void pick()}>
                      选择目录
                    </button>
                    <label>
                      新文件名（不含扩展名）
                      <input
                        value={filename}
                        onChange={(e) => setFilename(e.target.value)}
                      />
                    </label>
                    <label>
                      格式
                      <select
                        value={format}
                        onChange={(e) => setFormat(e.target.value)}
                      >
                        <option value="json">JSON</option>
                        <option value="gia">GIA</option>
                        <option value="png">PNG</option>
                      </select>
                    </label>
                    <button
                      disabled={
                        disabled ||
                        !directory ||
                        !filenameValid ||
                        (format === "png" && !wpf)
                      }
                      onClick={() => void exportGraph()}
                    >
                      导出新文件
                    </button>
                  </details>
                </>
              )}
            </section>
          </div>
          <section className="level-edit">
            <h3>后台修改普通图</h3>
            <p>
              修改前先预演，确认后自动创建备份，再按同一磁盘修订提交。复合图不在此处修改。
            </p>
            {wpf && (
              <p>
                请先关闭 WPF 会话，再以后台模式重新打开关卡，避免覆盖画布草稿。
              </p>
            )}
            <label>
              操作
              <select
                value={operation}
                onChange={(e) =>
                  setOperation(e.target.value as "create" | "rename")
                }
              >
                <option value="create">新建普通图</option>
                <option value="rename">重命名选中的普通图</option>
              </select>
            </label>
            {operation === "create" ? (
              <div className="level-filters">
                <label>
                  图族
                  <input
                    value={family}
                    onChange={(e) => setFamily(e.target.value)}
                  />
                </label>
                <label>
                  文件夹 ID
                  <input
                    value={folder}
                    onChange={(e) => setFolder(e.target.value)}
                  />
                </label>
              </div>
            ) : (
              <p>
                目标：
                {selected?.kind === "ordinary"
                  ? `${selected.name || "未命名"} · ${graphKey(selected)}`
                  : "请先选择普通图"}
              </p>
            )}
            <label>
              名称
              <input value={name} onChange={(e) => setName(e.target.value)} />
            </label>
            <button
              disabled={
                disabled ||
                wpf ||
                !name.trim() ||
                (operation === "create" &&
                  (!family.trim() || !folder.trim())) ||
                (operation === "rename" && selected?.kind !== "ordinary")
              }
              onClick={() => void preview()}
            >
              预演
            </button>
            {plan && (
              <div className="level-plan">
                <p>
                  预演成功：
                  {plan.operation === "graph.create" ? "新建" : "改名"}{" "}
                  {plan.args.name} · 图族 {plan.args.family} ·{" "}
                  {plan.args.id
                    ? `图 ID ${plan.args.id}`
                    : `文件夹 ${plan.args.folderId}`}
                  <br />
                  基底{" "}
                  <code title={plan.revision}>
                    {plan.revision.slice(0, 12)}
                  </code>
                  <br />
                  候选{" "}
                  <code title={plan.candidate}>
                    {plan.candidate.slice(0, 12)}
                  </code>
                </p>
                <label className="level-confirm">
                  <input
                    type="checkbox"
                    checked={confirmed}
                    onChange={(e) => setConfirmed(e.target.checked)}
                  />
                  我已核对目标和修订，确认备份后提交
                </label>
                <button
                  disabled={
                    disabled ||
                    wpf ||
                    !confirmed ||
                    current.revision !== plan.revision
                  }
                  onClick={() => void commit()}
                >
                  备份并提交
                </button>
              </div>
            )}
          </section>
        </>
      )}
      {tab === "references" && (
        <section>
          <h3>信号与资源引用（磁盘）</h3>
          <p>
            资源索引覆盖文档依赖和 PlayerBP 图挂载；信号引用可定位到 WPF 节点。
          </p>
          <button disabled={disabled} onClick={() => void loadRefs()}>
            读取信号与资源
          </button>
          <label>
            筛选名称或资源键
            <input
              value={refFilter}
              onChange={(e) => {
                setRefFilter(e.target.value);
                setSignalPage(0);
                setResourcePage(0);
              }}
            />
          </label>
          <div className="level-columns">
            <div>
              <h3>信号</h3>
              {signalRefs && (
                <div className="level-reference-result">
                  <h4>{signalRefs.name} 的引用</h4>
                  {!signalRefs.references.length ? (
                    <p>没有索引到引用。</p>
                  ) : (
                    <div className="level-reference-list">
                      {signalRefs.references.map((x, i) => (
                        <div className="level-ref" key={i}>
                          <span>
                            {x.role} · {x.graphName || "未命名"} · {x.family}/
                            {x.id} · 节点 {x.nodeId}
                          </span>
                          <button
                            disabled={disabled || !wpf}
                            onClick={() => void locate(x)}
                          >
                            WPF 定位
                          </button>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              )}
              <PagedList
                items={matchingSignals}
                page={signalPage}
                onPage={setSignalPage}
                render={(x, i) => (
                  <button
                    className="level-row"
                    key={`${x.name}/${i}`}
                    disabled={disabled}
                    onClick={() => void signal(x.name)}
                  >
                    {x.name || "未命名"} · 修订 {x.revision}
                  </button>
                )}
              />
            </div>
            <div>
              <h3>资源</h3>
              {resourceRefs && (
                <div className="level-reference-result">
                  <h4>资源 {keyText(resourceRefs.key)} 的引用</h4>
                  <p>已索引：{resourceRefs.indexed?.join("、") || "未提供"}</p>
                  {resourceRefs.items.length ? (
                    <div className="level-reference-list">
                      {resourceRefs.items.map((item, i) => (
                        <div className="level-ref" key={i}>
                          {keyText(item.from)} → {keyText(item.to)} ·{" "}
                          {item.field}
                        </div>
                      ))}
                    </div>
                  ) : (
                    <p>没有索引到引用。</p>
                  )}
                </div>
              )}
              <PagedList
                items={matchingResources}
                page={resourcePage}
                onPage={setResourcePage}
                render={(x, i) => (
                  <button
                    className="level-row"
                    key={`${keyText(x.key)}/${i}`}
                    disabled={disabled}
                    onClick={() => void resource(x.key)}
                  >
                    {keyText(x.key)}
                  </button>
                )}
              />
            </div>
          </div>
        </section>
      )}
      {tab === "logs" && (
        <section>
          <h3>诊断日志</h3>
          <button
            disabled={disabled}
            onClick={async () => {
              const s = latest.current;
              const r = await runRef.current<{
                logs: { name: string; text: string }[];
              }>("diagnostics.logs", {
                session: s.session,
              });
              if (same(s) && r) setLogs(r.data.logs);
            }}
          >
            读取日志
          </button>
          {logs &&
            (logs.length ? (
              logs.map((log, i) => (
                <details key={i}>
                  <summary>{log.name}</summary>
                  <pre>{log.text}</pre>
                </details>
              ))
            ) : (
              <p>没有可用日志。</p>
            ))}
        </section>
      )}
    </div>
  );
}
