import React, { useEffect, useRef, useState } from "react";
import { host, type BridgeReply } from "./api.ts";
type Media = {
  mediaId: number;
  package: string;
  offset: number;
  length: number;
  languageId: number;
  sha256: string;
  source: string;
  actionId: number;
  soundId: number | null;
  trackId: number | null;
};
type Result = {
  version: string;
  sourceSha256: string;
  indexSha256: string;
  configCommit: string;
  summary: {
    type: string;
    total: number;
    bound: number;
    ambiguous: number;
    unresolved: number;
  }[];
  total: number;
  offset: number;
  items: {
    type: string;
    id: string;
    name: string | null;
    eventName: string;
    eventId: number;
    status: string;
    isComplete: boolean;
    media: Media[];
  }[];
};
const typeLabel = (v: string) =>
  v === "sfx" ? "音效" : v === "music" ? "音乐" : v;
const statusLabel = (v: string) =>
  ({ bound: "已绑定", ambiguous: "存在歧义", unresolved: "未解析" })[v] || v;
export function AudioBindings() {
  const [type, setType] = useState("");
  const [status, setStatus] = useState("");
  const [query, setQuery] = useState("");
  const [result, setResult] = useState<Result | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const sequence = useRef(0);
  async function load(offset: number, filters = { type, status, query }) {
    const n = ++sequence.current;
    setBusy(true);
    setError("");
    setResult(null);
    try {
      const reply = await host.call<BridgeReply<Result>>("audio.bindings", {
        ...(filters.type && { type: filters.type }),
        ...(filters.status && { status: filters.status }),
        ...(filters.query.trim() && { query: filters.query.trim() }),
        offset,
        limit: 20,
      });
      if (sequence.current === n) setResult(reply.data);
    } catch (e) {
      if (sequence.current === n) setError(String(e));
    } finally {
      if (sequence.current === n) setBusy(false);
    }
  }
  useEffect(() => {
    void load(0, { type: "", status: "", query: "" });
    return () => {
      sequence.current++;
    };
  }, []);
  function invalidate() {
    sequence.current++;
    setBusy(false);
    setResult(null);
    setError("");
  }
  return (
    <section className="audio-bindings">
      <p>
        查询已核验的音频索引快照。关卡使用资源编号，事件编号和媒体编号用于核对来源。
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
              <option value="sfx">音效</option>
              <option value="music">音乐</option>
            </select>
          </label>
          <label>
            核实结果
            <select
              value={status}
              onChange={(e) => {
                invalidate();
                setStatus(e.target.value);
              }}
            >
              <option value="">全部</option>
              <option value="bound">已绑定</option>
              <option value="ambiguous">存在歧义</option>
              <option value="unresolved">未解析</option>
            </select>
          </label>
          <label>
            检索
            <input
              value={query}
              maxLength={128}
              placeholder="资源编号、名称、事件或媒体编号"
              onChange={(e) => {
                invalidate();
                setQuery(e.target.value);
              }}
            />
          </label>
        </div>
        <div className="actions">
          <button disabled={busy} type="submit">
            查询
          </button>
        </div>
      </form>
      {busy && <p role="status">正在查询…</p>}
      {error && (
        <div className="error" role="alert">
          {error.includes("AUDIO_INDEX_MISSING") ||
          error.includes("音频绑定索引不存在")
            ? "缺少音频索引，请运行 scripts/prepare-audio.ps1 生成索引。"
            : error}
        </div>
      )}
      {result && (
        <div className="data-results">
          <h3>全部音频的绑定情况</h3>
          {result.summary.map((s) => (
            <div className="data-row" key={s.type}>
              <strong>{typeLabel(s.type)}</strong>
              <span>
                总计 {s.total} · 已绑定 {s.bound} · 存在歧义 {s.ambiguous} ·
                未解析 {s.unresolved}
              </span>
            </div>
          ))}
          <details className="audio-evidence">
            <summary>索引来源</summary>
            <p>
              版本：{result.version}
              <br />
              配置提交：{result.configCommit}
              <br />
              音频包汇总 SHA-256：{result.sourceSha256}
              <br />
              索引 SHA-256：{result.indexSha256}
            </p>
          </details>
          <h3>绑定结果（{result.total} 条）</h3>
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
          {!result.items.length && <p>没有匹配结果</p>}
          {result.items.map((item) => (
            <div className="audio-item" key={`${item.type}-${item.id}`}>
              <strong>
                {item.name || "未命名"} · {typeLabel(item.type)} · 资源编号{" "}
                {item.id}
              </strong>
              <p>
                {statusLabel(item.status)} ·{" "}
                {item.isComplete ? "已核对播放路径" : "播放路径不完整"}
              </p>
              <details className="audio-evidence">
                <summary>查看证据（{item.media.length} 个媒体记录）</summary>
                <p>
                  事件名称：{item.eventName}
                  <br />
                  事件编号：{item.eventId}
                </p>
                {item.media.map((m, i) => (
                  <div className="audio-media" key={i}>
                    <strong>媒体编号 {m.mediaId}</strong>
                    <p>
                      包：{m.package}
                      <br />
                      偏移 {m.offset} 字节 · 长度 {m.length} 字节 · 语言编号
                      {m.languageId}
                      <br />
                      来源：{m.source}
                      <br />
                      动作编号：{m.actionId} · 声音编号：{m.soundId ?? "无"} ·
                      音轨编号：{m.trackId ?? "无"}
                      <br />
                      SHA-256：{m.sha256}
                    </p>
                  </div>
                ))}
              </details>
            </div>
          ))}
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
        </div>
      )}
    </section>
  );
}
