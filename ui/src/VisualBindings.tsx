import React, { useEffect, useRef, useState } from "react";
import { host, type BridgeReply } from "./api.ts";
type Item = {
  type: string;
  id: string;
  name?: string;
  nameSource?: string;
  category?: string;
  resourceId?: string;
  resourceKey?: string;
  reference?: string;
  assetName?: string;
  assetPath?: string;
  guid?: string;
  width?: number;
  height?: number;
  tags?: string[];
  modelId?: string;
  iconSource?: string;
  iconSourceId?: string;
  entityName?: string;
  outfitName?: string;
  groupId?: string;
  iconPathHash?: string;
  durationSeconds?: number;
  effectType?: string;
  kind?: string;
  iconType?: string;
};
type Preview = {
  type: string;
  id: string;
  state: string;
  name?: string;
  source?: string;
  sha256?: string;
};
type Result = {
  version: string;
  sourceSha256: string;
  indexSha256: string;
  configCommit: string;
  summary: {
    type: string;
    total: number;
    named: number;
    iconPaths: number;
    resourceIds: number;
  }[];
  total: number;
  offset: number;
  items: Item[];
  previews: Preview[];
};
const labels: Record<string, string> = {
  image: "UI 图片",
  ui_effect: "UI 特效",
  icon: "图标",
  effect: "关卡特效",
  object: "官方对象",
};
const states: Record<string, string> = {
  notConfigured: "未配置",
  notApplicable: "不适用",
  missing: "缺失",
  listed: "清单已列出，未核验",
  verified: "与本机清单相符",
  mismatch: "与本机清单不符",
  unavailable: "不可用",
};
const sources: Record<string, string> = {
  imageCatalog: "图片历史清单",
  uiEffectCatalog: "UI 特效历史清单",
  editorExport: "编辑器导出清单",
  direct: "对象直接关联",
  group: "同组对象继承",
  absent: "无图标",
  resourcePath: "资源路径",
  BeyondGadgetList: "官方对象列表（BeyondGadgetList）",
  BeyondOfficialEntity: "官方实体表（BeyondOfficialEntity）",
  BeyondNpcPrefabAppearance: "NPC 预设外观表（BeyondNpcPrefabAppearance）",
  "BeyondEffect.LEMCMECBMGO": "关卡特效表名称字段（BeyondEffect.LEMCMECBMGO）",
  "BeyondIcon.JEDPNIDICDG": "图标表名称字段（BeyondIcon.JEDPNIDICDG）",
  "BeyondUIEffect.GKCMEECKFFN":
    "UI 特效表名称字段（BeyondUIEffect.GKCMEECKFFN）",
};
export function VisualBindings() {
  const [type, setType] = useState("");
  const [query, setQuery] = useState("");
  const [verify, setVerify] = useState(false);
  const [result, setResult] = useState<Result | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const sequence = useRef(0);
  function invalidate() {
    sequence.current++;
    setBusy(false);
    setResult(null);
    setError("");
  }
  async function load(offset: number, filters = { type, query, verify }) {
    const n = ++sequence.current;
    setBusy(true);
    setError("");
    setResult(null);
    try {
      const reply = await host.call<BridgeReply<Result>>("visual.bindings", {
        ...(filters.type && { type: filters.type }),
        ...(filters.query.trim() && { query: filters.query.trim() }),
        offset,
        limit: 20,
        verify: filters.verify,
      });
      if (sequence.current === n) setResult(reply.data);
    } catch (e) {
      if (sequence.current === n) setError(String(e));
    } finally {
      if (sequence.current === n) setBusy(false);
    }
  }
  useEffect(() => {
    void load(0, { type: "", query: "", verify: false });
    return () => {
      sequence.current++;
    };
  }, []);
  const page = result && (
    <div className="actions">
      <button
        disabled={busy || result.offset === 0}
        onClick={() => void load(Math.max(0, result.offset - 20))}
      >
        上一页
      </button>
      <span>
        {result.total ? result.offset + 1 : 0}–
        {Math.min(result.offset + 20, result.total)} / {result.total}
      </span>
      <button
        disabled={busy || result.offset + 20 >= result.total}
        onClick={() => void load(result.offset + 20)}
      >
        下一页
      </button>
    </div>
  );
  return (
    <section className="visual-bindings">
      <p>
        查询图像与特效索引。历史预览核验仅表示与本机清单相符，不代表 7.3
        素材本体已验证。
      </p>
      <form
        onSubmit={(e) => {
          e.preventDefault();
          void load(0);
        }}
      >
        <div className="audio-filters">
          <label>
            类型
            <select
              value={type}
              onChange={(e) => {
                invalidate();
                setType(e.target.value);
              }}
            >
              <option value="">全部</option>
              {Object.entries(labels).map(([v, l]) => (
                <option key={v} value={v}>
                  {l}
                </option>
              ))}
            </select>
          </label>
          <label>
            检索
            <input
              value={query}
              maxLength={128}
              placeholder="名称、编号、路径或标签"
              onChange={(e) => {
                invalidate();
                setQuery(e.target.value);
              }}
            />
          </label>
        </div>
        <label className="visual-check">
          <input
            type="checkbox"
            checked={verify}
            onChange={(e) => {
              invalidate();
              setVerify(e.target.checked);
            }}
          />
          核验本页本地预览文件
        </label>
        <div className="actions">
          <button disabled={busy} type="submit">
            查询
          </button>
        </div>
      </form>
      {busy && <p role="status">正在查询…</p>}
      {error && (
        <div className="error" role="alert">
          {error.includes("VISUAL_INDEX_MISSING") ||
          /缺少.*(视觉|图像|素材).*索引|索引不存在/.test(error)
            ? "缺少图像与特效索引，请运行 scripts/prepare-visual.ps1 生成索引。"
            : error}
        </div>
      )}
      {result && (
        <div className="data-results">
          <details className="audio-evidence">
            <summary>索引摘要与来源</summary>
            <p>
              版本 {result.version} · 配置提交 {result.configCommit}
              <br />
              来源 SHA-256：{result.sourceSha256}
              <br />
              索引 SHA-256：{result.indexSha256}
            </p>
            {result.summary?.map((s) => (
              <p key={s.type}>
                {labels[s.type] || s.type}：{s.total} 条 · 有名称 {s.named} ·
                有图标路径 {s.iconPaths} · 有资源编号 {s.resourceIds}
              </p>
            ))}
          </details>
          <h3>查询结果（{result.total} 条）</h3>
          {page}
          {!result.items.length && <p>没有匹配结果</p>}
          {result.items.map((item) => {
            const preview = result.previews?.find(
              (p) => p.type === item.type && p.id === item.id,
            );
            const pathName = item.reference
              ?.replace(/\\/g, "/")
              .split("/")
              .filter(Boolean)
              .pop();
            const title =
              item.name || (pathName ? `路径名 ${pathName}` : "未命名");
            const fields: [string, unknown][] = [
              [
                "名称来源",
                item.nameSource &&
                  (sources[item.nameSource] || item.nameSource),
              ],
              ["分类", item.category],
              ["标签", item.tags?.join("、")],
              ["资源编号", item.resourceId],
              ["64 位资源键", item.resourceKey],
              ["原始资源路径", item.assetPath],
              ["资源名称", item.assetName],
              ["GUID", item.guid],
              [
                "尺寸",
                item.width != null && item.height != null
                  ? `${item.width} × ${item.height}`
                  : null,
              ],
              [
                item.type === "icon" || item.type === "effect"
                  ? "图标或缩略图引用路径"
                  : "引用路径",
                item.reference,
              ],
              ["图标路径哈希", item.iconPathHash],
              ["对象类型", item.kind],
              ["模型编号", item.modelId],
              ["实体名称", item.entityName],
              ["外观名称", item.outfitName],
              ["外观组编号", item.groupId],
              [
                "图标来源",
                item.iconSource &&
                  (sources[item.iconSource] || item.iconSource),
              ],
              ["图标来源对象编号", item.iconSourceId],
              ["图标类型", item.iconType],
              ["特效类型", item.effectType],
              [
                "时长",
                item.durationSeconds === -1
                  ? "未指定固定时长（原始值 -1）"
                  : item.durationSeconds != null
                    ? `${item.durationSeconds} 秒`
                    : null,
              ],
            ];
            return (
              <div className="audio-item" key={`${item.type}-${item.id}`}>
                <strong>
                  {title} · ID {item.id} · {labels[item.type] || item.type}
                </strong>
                <p>
                  本地历史预览：
                  {preview
                    ? states[preview.state] || preview.state
                    : "未返回状态"}
                </p>
                <details className="audio-evidence">
                  <summary>查看字段与来源</summary>
                  {fields
                    .filter(
                      ([, v]) => v !== null && v !== undefined && v !== "",
                    )
                    .map(([k, v]) => (
                      <div key={k}>
                        {k}：{String(v)}
                      </div>
                    ))}
                  {preview && (
                    <p>
                      预览来源：
                      {sources[preview.source || ""] ||
                        preview.source ||
                        "未提供"}
                      <br />
                      预览名称：{preview.name || "未提供"}
                      {preview.sha256 && (
                        <>
                          <br />
                          预览 SHA-256：{preview.sha256}
                        </>
                      )}
                    </p>
                  )}
                </details>
              </div>
            );
          })}
          {page}
        </div>
      )}
    </section>
  );
}
