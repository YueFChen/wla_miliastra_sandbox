import { VisualBindings } from "./VisualBindings.tsx";
import { AudioBindings } from "./AudioBindings.tsx";
import { LocalSources } from "./LocalSources.tsx";
import React, { useState } from "react";
import { host, type BridgeReply } from "./api.ts";
import {
  name,
  previewName,
  sourceName,
  directionName,
  typeName,
  categoryName,
} from "./dataLabels.ts";
interface Item {
  type: string;
  id: string;
  name?: string;
  localName?: string;
  source?: string;
  status?: string;
  hasPreview: boolean;
  previewStatus?: string;
}
interface Pin {
  number: number;
  index?: number;
  name?: string;
  direction?: string;
  typeName?: string;
  typeCode?: number;
  complete: boolean;
}
export interface Node {
  id: string;
  name?: string;
  graphFamilies: number[];
  nativeKeys?: string[];
  pins: Pin[];
}
interface Count {
  type: string;
  count?: number;
  added: number;
  removed: number;
  changed: number;
}
interface Summary {
  type: string;
  official: number;
  local: number;
  missingLocal: number;
  localOnly: number;
  nameChanged: number;
  hasPreview: number;
  verified: number;
  missingFile: number;
  hashMismatch: number;
  unverifiable: number;
}
interface Data {
  version: string;
  packSha256: string;
  from: string;
  to: string;
  counts?: Count[];
  nodeSummary?: {
    added: number;
    removed: number;
    changed: number;
    comparableChanges: number;
    metadataOnlyChanges: number;
    incompleteComparisons: number;
    coverageOnlyChanges: number;
    truncatedPins: number;
    confirmed: {
      id: string;
      beforeName?: string;
      afterName?: string;
      categories: string[];
    }[];
  };
  summary?: Summary[];
  items?: Item[];
  total: number;
  warnings?: { type: string; message: string }[];
  node?: Node;
}
export function NodeDetail({ node }: { node: Node }) {
  return (
    <section className="node-detail">
      <h3>
        {node.name || "节点详情"} · {node.id}
      </h3>
      <p>图族：{node.graphFamilies?.join("、") || "未提供"}</p>
      <p>原生键：{node.nativeKeys?.join("、") || "未提供"}</p>
      <h4>引脚</h4>
      {!node.pins?.length && <p>无引脚资料</p>}
      {node.pins?.map((pin, i) => (
        <div className="data-row" key={i}>
          <strong>{pin.name || `引脚 ${pin.number}`}</strong>
          <span>
            {pin.direction ? directionName(pin.direction) : "方向未知"} · 索引{" "}
            {pin.index ?? "未知"}
            {!pin.direction?.startsWith("execution") && (
              <>
                {" "}
                ·{" "}
                {pin.typeName
                  ? typeName(pin.typeName)
                  : pin.typeCode != null
                    ? `类型 ${pin.typeCode}`
                    : "类型未知"}
              </>
            )}{" "}
            · {pin.complete ? "完整" : "资料不完整"}
          </span>
        </div>
      ))}
    </section>
  );
}
export function DataWorkbench() {
  const [tab, setTab] = useState("搜索"),
    [type, setType] = useState(""),
    [query, setQuery] = useState(""),
    [status, setStatus] = useState(""),
    [offset, setOffset] = useState(0),
    [path, setPath] = useState(""),
    [data, setData] = useState<Data | null>(null),
    [node, setNode] = useState<Node | null>(null),
    [error, setError] = useState(""),
    [busy, setBusy] = useState(false),
    [verified, setVerified] = useState(false);
  async function call(method: string, params: object = {}) {
    setBusy(true);
    setError("");
    try {
      return (await host.call<BridgeReply<Data>>(method, params)).data;
    } catch (e) {
      setError(String(e));
      return null;
    } finally {
      setBusy(false);
    }
  }
  async function audit(o = 0, v = false) {
    setOffset(o);
    setVerified(v);
    setData(
      await call("assets.audit", {
        ...(type ? { type } : {}),
        ...(status ? { status } : {}),
        offset: o,
        limit: 50,
        verify: v,
      }),
    );
  }
  async function pick() {
    setBusy(true);
    setError("");
    try {
      const r = await host.call<{ paths: string[] }>("pick_path", {
        kind: "directory",
      });
      if (r.paths?.length) {
        setPath(r.paths[0]);
        setData(null);
      }
    } catch (e) {
      setError(String(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className="data-workbench">
      <h2>数据与素材</h2>
      <p>查询版本资料、检查本地覆盖并对比数据包，无需打开关卡。</p>
      <div className="actions">
        {[
          "本机原件",
          "搜索",
          "音频绑定",
          "图像与特效",
          "覆盖统计",
          "版本对比",
          "数据状态",
        ].map((t) => (
          <button
            key={t}
            className={tab === t ? "active" : ""}
            disabled={busy}
            aria-pressed={tab === t}
            onClick={() => {
              setTab(t);
              setData(null);
              setNode(null);
              setError("");
              setType("");
              setStatus("");
              setOffset(0);
              setVerified(false);
            }}
          >
            {t}
          </button>
        ))}
      </div>
      {tab === "本机原件" && <LocalSources />}
      {tab === "音频绑定" && <AudioBindings />}
      {tab === "图像与特效" && <VisualBindings />}
      {error && (
        <div className="error" role="alert">
          {error}
        </div>
      )}
      {busy && <p role="status">正在查询…</p>}
      {(tab === "搜索" || tab === "覆盖统计") && (
        <>
          <label>
            类型
            <select
              value={type}
              disabled={busy}
              onChange={(e) => {
                setType(e.target.value);
                setData(null);
                setNode(null);
              }}
            >
              <option value="">全部</option>
              {(tab === "搜索"
                ? [
                    "sfx",
                    "music",
                    "image",
                    "ui_effect",
                    "icon",
                    "effect",
                    "object",
                    "node_definition",
                  ]
                : ["sfx", "music", "image", "ui_effect"]
              ).map((x) => (
                <option key={x} value={x}>
                  {name(x)}
                </option>
              ))}
            </select>
          </label>
          {tab === "搜索" ? (
            <>
              <label>
                名称或 ID
                <input
                  onKeyDown={(e) => {
                    if (e.key === "Enter")
                      document.getElementById("data-search")?.click();
                  }}
                  value={query}
                  disabled={busy}
                  onChange={(e) => {
                    setQuery(e.target.value);
                    setData(null);
                    setNode(null);
                  }}
                />
              </label>
              <button
                id="data-search"
                disabled={busy}
                onClick={async () => {
                  setNode(null);
                  setData(
                    await call("assets.search", {
                      ...(type ? { type } : {}),
                      ...(query ? { query } : {}),
                      limit: 50,
                    }),
                  );
                }}
              >
                搜索
              </button>
            </>
          ) : (
            <>
              <label>
                覆盖状态
                <select
                  value={status}
                  disabled={busy}
                  onChange={(e) => {
                    setStatus(e.target.value);
                    setData(null);
                  }}
                >
                  <option value="">全部</option>
                  {["matched", "missingLocal", "localOnly", "nameChanged"].map(
                    (x) => (
                      <option key={x} value={x}>
                        {name(x)}
                      </option>
                    ),
                  )}
                </select>
              </label>
              <div className="actions">
                <button disabled={busy} onClick={() => void audit(0, false)}>
                  查看覆盖
                </button>
                <button disabled={busy} onClick={() => void audit(0, true)}>
                  校验本机预览文件
                </button>
              </div>
              <p>
                默认仅读取索引；校验会读取本机预览文件。图片与 UI
                特效为本地素材分类，原生图标和特效可在搜索中查询。
              </p>
            </>
          )}
        </>
      )}
      {tab === "版本对比" && (
        <>
          <label>
            基线包目录
            <input
              value={path}
              disabled={busy}
              onChange={(e) => {
                setPath(e.target.value);
                setData(null);
              }}
              placeholder="包含 manifest.json 的目录"
            />
          </label>
          <div className="actions">
            <button disabled={busy} onClick={() => void pick()}>
              选择目录
            </button>
            <button
              disabled={busy || !path}
              onClick={async () =>
                setData(await call("data.compare", { baselinePath: path }))
              }
            >
              只读对比
            </button>
          </div>
          <p>选择一份本机版本包，与当前数据包只读对比。</p>
        </>
      )}
      {tab === "数据状态" && (
        <button
          disabled={busy}
          onClick={async () => setData(await call("data.status"))}
        >
          核验当前数据包
        </button>
      )}
      {data && (
        <div className="data-results">
          {data.version && (
            <p>
              当前版本：{data.version} · 指纹：<code>{data.packSha256}</code>
            </p>
          )}
          {data.counts && (
            <>
              <h3>
                {tab === "版本对比"
                  ? `${data.from} → ${data.to} 分类变化`
                  : "分类数量"}
              </h3>
              {data.counts.map((x) => (
                <div className="data-row" key={x.type}>
                  <strong>{name(x.type)}</strong>
                  <span>
                    {x.count !== undefined
                      ? `${x.count} 条`
                      : `新增 ${x.added} · 移除 ${x.removed} · 变化 ${x.changed}`}
                  </span>
                </div>
              ))}
              {tab === "数据状态" && (
                <p>
                  总计{" "}
                  {data.counts.reduce((n: number, x) => n + (x.count || 0), 0)}{" "}
                  条
                </p>
              )}
            </>
          )}
          {data.nodeSummary && (
            <p>
              节点（各项可能重叠）：新增 {data.nodeSummary.added} · 移除{" "}
              {data.nodeSummary.removed} · 已核实变化{" "}
              {data.nodeSummary.comparableChanges}
              <br />
              仅元数据 {data.nodeSummary.metadataOnlyChanges} · 无法完整判定{" "}
              {data.nodeSummary.incompleteComparisons} · 仅旧数据覆盖差异{" "}
              {data.nodeSummary.coverageOnlyChanges} · 引脚截断{" "}
              {data.nodeSummary.truncatedPins}
              <br />
              原始记录变化不等同于行为变化；覆盖差异表示资料完整度变化。
            </p>
          )}
          {!!data.nodeSummary?.confirmed?.length && (
            <section>
              <h3>已核实的节点差异</h3>
              {data.nodeSummary.confirmed.map((change) => (
                <div className="data-row" key={change.id}>
                  <strong>
                    {change.afterName || change.beforeName || change.id}
                  </strong>
                  <span>
                    ID {change.id} ·{" "}
                    {change.beforeName &&
                    change.afterName &&
                    change.beforeName !== change.afterName
                      ? `${change.beforeName} → ${change.afterName} · `
                      : ""}
                    {change.categories.map(categoryName).join("、")}
                  </span>
                </div>
              ))}
            </section>
          )}
          {data.summary && (
            <>
              <h3>分类覆盖</h3>
              <div className="coverage-scroll">
                <table className="coverage-table">
                  <thead>
                    <tr>
                      <th>分类</th>
                      <th>版本数</th>
                      <th>本地数</th>
                      <th>缺口</th>
                      <th>名称变化</th>
                      <th>预览</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.summary.map((x) => {
                      const localOnly =
                        x.type === "image" || x.type === "ui_effect";
                      return (
                        <tr key={x.type}>
                          <th>{name(x.type)}</th>
                          <td>{localOnly ? "仅本地" : x.official}</td>
                          <td>{x.local}</td>
                          <td>{localOnly ? "—" : x.missingLocal}</td>
                          <td>{localOnly ? "—" : x.nameChanged}</td>
                          <td>
                            索引 {x.hasPreview}
                            {verified &&
                              ` · 校验 ${x.verified} · 缺失 ${x.missingFile} · 不符 ${x.hashMismatch} · 不可校验 ${x.unverifiable}`}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </>
          )}
          {data.items && (
            <>
              <h3>
                {tab === "覆盖统计" ? `明细（${data.total} 条）` : "搜索结果"}
              </h3>
              {!data.items.length && <p className="empty">没有匹配结果</p>}
              {data.items.map((x) => (
                <div className="data-row" key={`${x.type}-${x.id}`}>
                  <strong>{x.name || x.localName || "未命名"}</strong>
                  <span>
                    {name(x.type)} · ID {x.id}{" "}
                    {x.source && `· ID 来源 ${sourceName(x.source)}`}{" "}
                    {x.status && `· ${name(x.status)}`}{" "}
                    {x.localName &&
                      x.localName !== x.name &&
                      `· 本地名称 ${x.localName}`}{" "}
                    ·{" "}
                    {x.previewStatus
                      ? previewName(x.previewStatus)
                      : x.hasPreview
                        ? "索引声明预览，未校验"
                        : "索引未声明预览"}
                  </span>
                  {x.type === "node_definition" && (
                    <button
                      disabled={busy}
                      onClick={async () => {
                        const r = await call("node.definition", {
                          id: String(x.id),
                        });
                        setNode(r?.node || null);
                      }}
                    >
                      查看节点
                    </button>
                  )}
                  {node?.id === x.id && <NodeDetail node={node} />}
                </div>
              ))}
              {tab === "覆盖统计" && (
                <div className="actions">
                  <button
                    disabled={busy || !offset}
                    onClick={() => void audit(Math.max(0, offset - 50))}
                  >
                    上一页
                  </button>
                  <span>
                    {data.total ? offset + 1 : 0}–
                    {Math.min(offset + 50, data.total)} / {data.total}
                  </span>
                  <button
                    disabled={busy || offset + 50 >= data.total}
                    onClick={() => void audit(offset + 50)}
                  >
                    下一页
                  </button>
                </div>
              )}
            </>
          )}
          {data.warnings?.map((w, i: number) => (
            <p className="notice" key={i}>
              {typeof w === "string" ? w : w.message}
            </p>
          ))}
        </div>
      )}
    </div>
  );
}
