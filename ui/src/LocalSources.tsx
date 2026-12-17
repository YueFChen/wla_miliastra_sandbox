import React, { useState } from "react";
import { host, type BridgeReply } from "./api.ts";
import { NodeDetail, type Node } from "./DataWorkbench.tsx";

type VersionCheck = {
  status: string;
  reason: string;
  gameVersion: string | null;
  editorVersion: string | null;
  expectedGameVersion: string | null;
  expectedEditorVersion: string | null;
};
type Inspection = {
  gameVersion: string;
  editorVersion: string;
  sourceSha256: string;
  inputFiles: number;
  nodes: number;
  nativeKeys: number;
  prefabs: number;
  models: number;
  baselineSha256: string | null;
  nodeDataMatches: boolean | null;
  prefabBodiesMatch: boolean | null;
  modelDataMatches: boolean | null;
  fields: { name: string; source: string }[];
};
type SourceItem = {
  id: string;
  type: string;
  name?: string | null;
  kind?: number | null;
  modelId?: number | null;
  graphFamilies?: number[] | null;
};
type SearchResult = {
  version: string;
  sourceSha256: string;
  total: number;
  items: SourceItem[];
};
const fieldNames: Record<string, string> = {
  node_definitions: "节点定义",
  prefab_bodies: "预制体原件",
  object_types: "对象类型",
  model_ids: "模型 ID",
  model_defaults: "模型默认值",
  object_names: "对象名称",
  object_icons: "对象图标",
  base_catalog: "基础目录",
};
const matchText = (value: boolean | null) =>
  value === null ? "未对比" : value ? "一致" : "不一致";
export function LocalSources() {
  const [versionCheck, setVersionCheck] = useState<VersionCheck | null>(null),
    [inspection, setInspection] = useState<Inspection | null>(null),
    [searchResult, setSearchResult] = useState<SearchResult | null>(null),
    [node, setNode] = useState<Node | null>(null),
    [type, setType] = useState("node_definition"),
    [query, setQuery] = useState(""),
    [busy, setBusy] = useState(false),
    [error, setError] = useState("");
  async function call<T>(method: string, params: object = {}) {
    setBusy(true);
    setError("");
    try {
      return (await host.call<BridgeReply<T>>(method, params)).data;
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      return null;
    } finally {
      setBusy(false);
    }
  }
  async function search() {
    setNode(null);
    setSearchResult(
      await call<SearchResult>("sources.search", {
        type,
        ...(query ? { query } : {}),
        limit: 50,
      }),
    );
  }
  return (
    <section className="local-sources">
      <h3>本机原件</h3>
      <p>
        只读查询已配置游戏目录中的原件，无需补充包。完整编辑需要已校验的补充包。
      </p>
      <div className="actions">
        <button
          disabled={busy}
          onClick={async () => {
            setVersionCheck(null);
            setInspection(null);
            setVersionCheck(await call<VersionCheck>("data.check_version"));
          }}
        >
          检查版本
        </button>
        <button
          disabled={busy}
          onClick={async () => {
            setInspection(null);
            setVersionCheck(null);
            setInspection(await call<Inspection>("data.sources"));
          }}
        >
          核验本机来源
        </button>
      </div>
      {versionCheck && (
        <p role="status">
          {versionCheck.reason}。本机游戏 {versionCheck.gameVersion ?? "未知"} · 编辑器{" "}
          {versionCheck.editorVersion ?? "未知"}。已适配游戏{" "}
          {versionCheck.expectedGameVersion ?? "未知"} · 编辑器{" "}
          {versionCheck.expectedEditorVersion ?? "未知"}。
          {versionCheck.status === "versionChanged" && " 请等待匹配版本适配。"}
          {versionCheck.status === "sourceChanged" && " 请先核验游戏安装完整性。"}
          {versionCheck.status === "notConfigured" && " 请在环境页选择游戏目录。"}
        </p>
      )}
      {busy && <p role="status">正在读取本机原件…</p>}
      {error && (
        <div className="error" role="alert">
          {error}
        </div>
      )}
      {inspection && (
        <div className="source-inspection">
          <h3>来源概览</h3>
          <p>
            游戏版本 {inspection.gameVersion} · 编辑器版本{" "}
            {inspection.editorVersion} · 输入文件 {inspection.inputFiles}
          </p>
          <div className="source-facts">
            {[
              ["节点定义", inspection.nodes],
              ["原生键", inspection.nativeKeys],
              ["预制体", inspection.prefabs],
              ["含模型 ID 的预制体", inspection.models],
            ].map(([label, value]) => (
              <div key={label}>
                <span>{label}</span>
                <strong>{value}</strong>
              </div>
            ))}
          </div>
          <h4>与当前运行包对比</h4>
          {!inspection.baselineSha256 && (
            <p>未部署补充包，尚无运行包可供对比。</p>
          )}
          <div className="source-statuses">
            {[
              ["节点", inspection.nodeDataMatches],
              ["预制体原件", inspection.prefabBodiesMatch],
              ["模型数据", inspection.modelDataMatches],
            ].map(([label, value]) => (
              <div key={String(label)}>
                <span>{label}</span>
                <strong
                  className={
                    value === null ? "pending" : value ? "matched" : "different"
                  }
                >
                  {value === null && !inspection.baselineSha256
                    ? "未部署补充包"
                    : matchText(value as boolean | null)}
                </strong>
              </div>
            ))}
          </div>
          <h4>字段来源</h4>
          <div className="source-groups">
            {[
              ["来自本机", "editor"],
              ["依赖补充包", "supplement"],
            ].map(([title, source]) => (
              <div key={source}>
                <strong>{title}</strong>
                <p>
                  {inspection.fields
                    .filter((field) => field.source === source)
                    .map((field) => fieldNames[field.name] || field.name)
                    .join("、") || "未提供"}
                </p>
              </div>
            ))}
          </div>
          <details>
            <summary>查看 SHA-256 指纹</summary>
            <p>
              本机原件：<code>{inspection.sourceSha256}</code>
              <br />
              当前运行包：<code>{inspection.baselineSha256 || "未部署"}</code>
            </p>
          </details>
        </div>
      )}
      <h3>查询原件</h3>
      <div className="source-search">
        <label>
          类型
          <select
            value={type}
            disabled={busy}
            onChange={(e) => {
              setType(e.target.value);
              setSearchResult(null);
              setNode(null);
            }}
          >
            <option value="node_definition">节点定义</option>
            <option value="object">预制体</option>
          </select>
        </label>
        <label>
          名称或 ID
          <input
            disabled={busy}
            value={query}
            onChange={(e) => {
              setQuery(e.target.value);
              setSearchResult(null);
              setNode(null);
            }}
            onKeyDown={(e) => {
              if (e.key === "Enter") void search();
            }}
            placeholder={
              type === "object" ? "预制体 ID 或模型 ID" : "节点名称或 ID"
            }
          />
        </label>
        <div className="actions">
          <button disabled={busy} onClick={() => void search()}>
            搜索本机原件
          </button>
        </div>
      </div>
      {searchResult && (
        <div className="data-results">
          <h3>查询结果（{searchResult.total} 条，最多显示 50 条）</h3>
          {!searchResult.items.length && <p className="empty">没有匹配结果</p>}
          {searchResult.items.map((item) => (
            <div className="data-row" key={`${item.type}-${item.id}`}>
              <strong>
                {item.name ||
                  (item.type === "object" ? "预制体" : "未命名节点")}
              </strong>
              <span>
                ID {item.id}
                {item.kind != null && ` · 类型 ${item.kind}`}
                {item.type === "object" &&
                  ` · 模型 ID ${item.modelId ?? "未提供"}`}
                {item.graphFamilies?.length
                  ? ` · 图族 ${item.graphFamilies.join("、")}`
                  : ""}
              </span>
              {item.type === "node_definition" && (
                <div className="actions">
                  <button
                    disabled={busy}
                    onClick={async () => {
                      const result = await call<{ node: Node }>(
                        "node.definition",
                        { id: String(item.id), source: "editor" },
                      );
                      setNode(result?.node || null);
                    }}
                  >
                    查看节点
                  </button>
                </div>
              )}
              {node?.id === item.id && <NodeDetail node={node} />}
            </div>
          ))}
        </div>
      )}
    </section>
  );
}
