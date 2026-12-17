import { useState } from "react";
type Props = {
  value: unknown;
  onSelectBackup: (id: string) => void;
  onSelectGraph: (family: string, id: string) => void;
};
type Item = Record<string, unknown>;
const labels: Record<string, string> = {
  name: "名称",
  id: "编号",
  family: "类型",
  message: "说明",
  severity: "级别",
  path: "路径",
  type: "类型",
  description: "描述",
  version: "版本",
  createdAt: "创建时间",
  created: "创建时间",
  status: "状态",
  detail: "详情",
  code: "规则",
  levelName: "关卡",
  revision: "修订",
  kind: "类型",
};
function display(value: unknown): string {
  if (value == null) return "—";
  return typeof value === "object" ? JSON.stringify(value) : String(value);
}
export function ResultView({ value, onSelectBackup, onSelectGraph }: Props) {
  const [detail, setDetail] = useState(false);
  const data = value && typeof value === "object" ? (value as Item) : {};
  const key = ["backups", "results", "graphs", "items", "sessions"].find((k) =>
    Array.isArray(data[k]),
  );
  const entry = key ? ([key, data[key]] as const) : undefined;
  const rows = entry ? (entry[1] as unknown[]) : [];
  return (
    <div className="result">
      <h3>操作结果</h3>
      {Array.isArray(data.warnings) && data.warnings.length > 0 && (
        <div className="notice" role="status">
          {data.warnings.map((warning, index) => (
            <p key={index}>{display(warning)}</p>
          ))}
        </div>
      )}
      {entry && (
        <>
          <p>共 {rows.length} 项</p>
          {rows.length === 0 ? (
            <div className="empty">暂无内容</div>
          ) : (
            <div className="result-list">
              {rows.map((row, i) => {
                const record =
                  row && typeof row === "object"
                    ? (row as Item)
                    : { value: row };
                const title =
                  record.name ??
                  record.title ??
                  record.message ??
                  record.id ??
                  record.path ??
                  `第 ${i + 1} 项`;
                return (
                  <div className="result-row" key={i}>
                    <strong>{display(title)}</strong>
                    <dl>
                      {Object.entries(record)
                        .filter(
                          ([k, v]) =>
                            !["name", "title", "message"].includes(k) &&
                            typeof v !== "object",
                        )
                        .map(([k, v]) => (
                          <div key={k}>
                            <dt>{labels[k] ?? k}</dt>
                            <dd>{display(v)}</dd>
                          </div>
                        ))}
                    </dl>
                    {entry[0] === "graphs" &&
                      typeof record.family === "string" &&
                      typeof record.id === "string" && (
                        <button
                          onClick={() =>
                            onSelectGraph(
                              record.family as string,
                              record.id as string,
                            )
                          }
                        >
                          选择此图
                        </button>
                      )}
                    {entry[0] === "backups" &&
                      typeof record.id === "string" && (
                        <button
                          onClick={() => onSelectBackup(record.id as string)}
                        >
                          选择此备份
                        </button>
                      )}
                  </div>
                );
              })}
            </div>
          )}
        </>
      )}
      {!entry && Object.keys(data).length > 0 && (
        <dl className="result-fields">
          {Object.entries(data)
            .filter(([, v]) => typeof v !== "object")
            .map(([k, v]) => (
              <div key={k}>
                <dt>{labels[k] ?? k}</dt>
                <dd>{display(v)}</dd>
              </div>
            ))}
        </dl>
      )}
      <button onClick={() => setDetail(!detail)}>
        {detail ? "隐藏详情" : "查看完整详情"}
      </button>
      {detail && <pre>{JSON.stringify(value, null, 2)}</pre>}
    </div>
  );
}
