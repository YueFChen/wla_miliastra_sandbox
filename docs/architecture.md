# 模块与依赖

## 进程与所有权

```mermaid
flowchart TD
  UI[React] --> Core[Assistant Core]
  Core -->|stdio NDJSON v1| Plugin[Rust 插件后端]
  Plugin -->|一次调用| Bridge[Miliastra.Bridge]
  MCP[MCP 客户端] -->|stdio| Bridge
  Bridge --> Application[Sandbox.Application]
  Application -->|用户命名管道| Session[NativeSession]
  Session --> Workspace[Sandbox.Workspace]
  Session --> Diagnostics[Sandbox.Diagnostics]
  Workspace --> Formats[Miliastra.Formats]
  Workspace --> Domain[Miliastra.Domain]
  Workspace --> Data[Miliastra.Data]
  Session <-->|回环 TCP| Editor[官方 WPF 与画布扩展]
  Application -->|在线会话管道| Editor
  Assets[Miliastra.Assets] --> Data
```

1. `package/manifest.json` 和 `package/contract.json` 描述宿主入口与调用范围。Rust 负责 WLA 协议和文件选择，业务请求交给 C#。前端不得直接调用 Tauri。
2. `Miliastra.Bridge.exe --call` 由本地后端启动，接收一行 UTF-8 JSON，包含 `method` 和 `params`。响应含 `status` 与 `data` 或结构化 `error`，关卡操作另带 `session` 和 `revision`。默认 MCP 入口服务于独立副本，使用 `--workspace-root` 指定副本根目录。
3. 每个离线宿主管理一个 GIL。读写请求通过当前用户命名管道传递，帧为四字节小端长度和 UTF-8 JSON。变更携带预期的 GIL SHA-256 与唯一请求号。不同内容必须使用新请求号。请求结果未知时先核对当前修订。
4. 画布窗口由官方编辑器承载。持久化文件与未提交画布是两份状态。PNG 依赖当前画布，已保存图记录由数据层读取。在线操作依赖游戏会话身份，离线快照不能替代服务器回执。
5. 运行时按 `WLA_SANDBOX_HOME` 寻址本机数据。数据包位于 `data/current`，编辑器副本位于 `editor`，独立关卡放入 `workspaces`。升级前请关闭相关 WPF、后台会话和外部 MCP 客户端，以免安装目录中的程序正在使用。

## 工作副本与桌面编辑

[WorkspaceService](../dotnet/Sandbox.Application/WorkspaceService.cs) 管理 `Home/workspaces` 下的登记副本。创建副本时验证 GIL 内部编号，目标统一为数字文件名。源文件名为纯数字或以十位编号开头时需与内部编号相符。未指定 `luaPath` 时取同级 `external_lua_file`，指定时只使用所选目录。复制前后核对文件集合和摘要，登记清单保留来源与初始哈希。清单不会随编辑重写。

桌面入口 `workspace.list` 只返回有效副本和跳过数。`workspace.export` 校验登记、来源路径与当前修订，按已保存内容重新收集 GIL、注释、日志设置和外部 Lua。输出父目录须位于工作副本区、原始关卡目录及原 Lua 目录之外。先写入 `.wla-export-partial-*`，校验后才改为正式文件夹名。中断时可能保留临时目录。导出不包含登记清单、图导出物或备份。

桌面[方法合同](../package/contract.json)将后台编辑限制为单步 `graph.create` 和 `graph.rename`。工作台预演后先创建备份，再带同一基底修订和新请求号提交并核对候选。画布连接期间工作台停用这两项后台操作。桌面资源列表仅取资源键，MCP 仍可读取完整记录。桌面副本创建、列表及导出接口不对 MCP 开放。

## 本机原件

[版本检查](pipeline.md#游戏更新后先检查版本)由 `EditorSources.CheckVersion` 提供给数据 CLI、MCP 和 WLA。它与原件读取共用本机路径、版本解析、清单和文件校验。检查不加载运行包，不执行编辑器，也不解码未知版本的内容。开发机的组合脚本负责准备同版输入并调用已有构建与比较入口。运行时无需网络或 Python。

`Miliastra.Data.EditorSources` 限定本机游戏根目录、版本、清单和文件集合，在解析前核对整体摘要。`EditorNodeReader` 负责节点键、引脚字段及中文文本，`EditorPrefabReader` 负责预制体编号、类型与已核实的模型字段。两者不加载历史表。`EditorBinding` 负责比较、合并受支持的补充字段，并验证生成包。CLI 与 WLA 部署走同一套逻辑。旧 Python 脚本可对独立导出做交叉验证，插件不启动 Python。

`Miliastra.Assets.NativeAudioIndex` 读取本机音频包的事件图和媒体目录。`AudioBindings` 负责校验外部配置与本机音频包、生成固定版本的[音频绑定索引](audio-bindings.md)并按条件查询。生成索引时由 CLI 调用库读取音频包。WLA 与 MCP 的 `audio.bindings` 只查本机快照，可选用同版数据补充名称。`AudioSourceAudit` 另提供基于 WEM 摘要的独立交叉检查。`assets.audit` 继续用于独立的本地清单与预览核验。

## 图像、特效与对象

`Miliastra.Assets.VisualBindings` 联结本机预制体、固定版本配置、中文文本和 UI 资源映射。生成时校验全部输入，查询时核验索引指纹和可选运行包。`VisualPreviews` 单独处理本机清单、预览核验和缺失状态。历史预览不会覆盖当前配置名或路径。WLA 与 MCP 共用[查询接口](mcp.md)，仅读取插件目录中的快照，不能由请求指定文件系统路径。

## 版本和部署

`profiles/cn.json` 同时供数据层、原生画布和本机部署使用。它绑定数据版本、经复核的整包指纹、编辑器及原件集合指纹和画布映射。修改后重新构建。安装时逐项核对编辑器清单，先在临时目录校验待切换文件。已有且匹配的编辑器可以复用。切换编辑器、数据、节点表、路径记录和可选音频与图像索引期间遇到异常时，按相反顺序恢复旧值。`setup-stage-*` 保留用于排查和恢复的旧内容。该机制未覆盖断电或进程被强制终止。

`Sandbox.Application/DataQueries.cs` 为桌面插件与 MCP 提供无会话查询。它调用数据和资源库并负责参数及路径限制。选择任意本机基线目录做版本对比的操作只开放给可信桌面入口。CLI 可独立运行完整对比和素材核查。

## 数据边界

`Miliastra.Data` 读取经校验的版本包。原始资源以版本、类型和编号共同识别。例如音效和音乐均存在编号 10001。编辑器图标和自定义 UI 图也有重号。

`Miliastra.Assets` 读取可选本机媒体目录、扩展标签和预览路径。素材的本机路径只用于预览。游戏关卡中使用对应类型的原生 ID。数据工具位于同一仓库并能独立构建，不启动 Core、游戏或 WPF。

知识库、素材浏览器、模拟器各自维护独立生命周期。沙箱可以仅凭匹配的运行数据和本机编辑器工作。历史 Python 适配器已从运行时移除，`tools/Data/inputs` 中的 Python 工具只用于在具备同版原始配置时重新生成输入。
