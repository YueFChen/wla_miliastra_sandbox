# 千星沙箱 MCP

`Miliastra.Bridge.exe` 默认用标准输入输出承载 MCP JSON-RPC。默认仅接受 `WLA_SANDBOX_HOME/workspaces` 中的工作副本；`--workspace-root <绝对路径>` 可改用已有的 `.miliastra` 副本根。每个关卡必须是根目录下一级 `<数字编号>-.../<编号>.gil`，带 `stage.json` 和匹配的 `levelId`；拒绝文件硬链接与目录重解析点。使用原工作区的 `tools/miliastra/stage.py`，或通过 WLA 创建包含 GIL、注释、日志配置及外部 Lua 的副本。

默认只公开离线工具。启动时显式加入 `--online` 才公开在线工具；在线保存是向游戏发送保存请求，不能把回执当作游戏已落盘。`--call` 是 WLA 可信本机接口，不受 MCP 副本目录限制，逐行输入单个 `{method,params}` 并返回标准 `status` 对象；不要将其作为不可信客户端入口。

可选 `--http --port 8765` 提供回环地址 `http://127.0.0.1:8765/mcp` 的无状态 Streamable HTTP POST。启动前必须设置至少 32 字符的 `WLA_MCP_TOKEN`，客户端使用 `Authorization: Bearer <token>`。服务拒绝 Origin 请求、非回环或非预期 Host、非 JSON 和大于 1 MiB 的请求；不提供 GET 事件流。令牌应单独保管，不写入仓库。默认 stdio 无需令牌。

## 打开关卡前可用的查询

| 方法 | 参数与用途 |
|---|---|
| `visual.bindings` | 查询[图像、特效与对象索引](visual-bindings.md)。`type` 可选 `image`、`ui_effect`、`icon`、`effect`、`object`。可选 `query` 最长 128 字符，`offset` 从 0 开始，`limit` 为 1–100，默认 20。`verify` 默认关闭 |
| `audio.bindings` | 查询[音频索引](audio-bindings.md)。可选 `type` 为 `sfx` 或 `music`，`status` 为 `bound`、`ambiguous` 或 `unresolved`。可选 `query` 最长 128 字符，`offset` 从 0 开始，`limit` 为 1–100，默认 20 |
| `data.check_version` | 空对象。对照本机安装与已支持的游戏版本、编辑器版本和来源摘要，返回[换版检查结果](pipeline.md#游戏更新后先检查版本)及原因。无需运行包，不接受外部路径 |
| `data.sources` | 空对象。核对已配置的游戏原件、计数、摘要和字段来源。未部署当前包时比较项为 `null` |
| `sources.search` | 直接查本机原件。必填 `type` 为 `node_definition` 或 `object`。可选 `query` 最长 128 个字符，`limit` 为 1–100，默认 20 |
| `data.status` | 空对象。返回生效版本、整包 SHA-256 和各类记录数 |
| `node.definition` | `{"id":"4561"}` 默认查运行包。传 `{"id":"337","source":"editor"}` 直接从本机原件查询。查看该定义的名称、图族、原生键和引脚。图中实例 ID 用于定位，不能代替定义 ID |
| `assets.search` | 可选 `type`、`query`、`limit`。例如 `{"type":"ui_effect","limit":10}`，返回元数据 |
| `assets.audit` | 例如 `{"type":"sfx","status":"missingLocal","offset":0,"limit":50}`。可选 `verify=true` 全量核验清单声明的本机预览文件 |

检查版本时，先看返回数据的 `status` 和 `reason`。`verified` 才表示原件通过校验。`gameVersion`、`editorVersion` 为本机值，`expectedGameVersion`、`expectedEditorVersion` 为插件支持值。版本不一致时不再解析原件，尚未核验的摘要可为空。运行包和可选索引的状态分别通过 `data.status`、`audio.bindings`、`visual.bindings` 查询。

以上查询均无需 `session`。原件查询只读已登记的游戏根目录，拒绝 MCP 传入路径。未部署补充包也可查 `data.sources`、`sources.search` 和 `source="editor"` 的节点。损坏包不会触发自动降级。每次原件查询重新核验来源，连续调用期间如 `sourceSha256` 变化，请重新查询。

`visual.bindings` 固定读取插件数据目录下的 `visual-bindings.json`。缺失或损坏时分别返回 `VISUAL_INDEX_MISSING`、`INVALID_VISUAL_INDEX`。传 `{"type":"image","query":"100001","verify":true}` 检索图片并核验本页预览。条目以 `type` 和 `id` 为准，`resourceId`、`resourceKey` 和 `iconPathHash` 含义不同。64 位整数按字符串处理。连续翻页应核对 `indexSha256` 一致。

`previews` 与 `items` 逐条对应。`listed` 表示本机清单中有记录，`verified` 表示文件与清单相符。另有 `notConfigured`、`notApplicable`、`missing`、`mismatch` 和 `unavailable`。预览状态不改变索引中的资源引用。特效编号与 UI 特效编号须分类型查询。

`audio.bindings` 只读取插件数据目录下已核验的 `audio-bindings.json`。缺少索引返回 `AUDIO_INDEX_MISSING`，损坏或不支持的索引返回 `INVALID_AUDIO_INDEX`。传 `{"type":"music","query":"10001"}` 检索音乐，传 `{"type":"sfx","query":"10001"}` 检索同号音效。优先返回完全匹配的资源编号。名称、事件名、事件编号和媒体编号也可检索。`summary` 统计全索引，`total` 统计筛选后的结果。连续翻页时应核对 `indexSha256` 一致。

核对支持 `sfx`、`music`、`image` 和 `ui_effect`，状态支持 `matched`、`missingLocal`、`localOnly` 和 `nameChanged`。每页 1–100 条。筛选仅作用于明细和 `total`，`summary` 汇总所有已配置目录。默认不检查媒体，详见[覆盖规则](asset-coverage.md)。

仅 WLA 可信本机调用可通过 `data.compare` 指定 `baselinePath` 的本机绝对目录，与生效包只读对比。返回分类计数、节点差异汇总及最多 100 条可核实的节点变更。完整明细用 CLI 的 `diff` 导出。MCP 不开放该路径能力。

## 工具

所有需要 `session` 的离线工具先通过 `session.open` 获取会话；重启后重新查询。`session.open` 的 `levelPath` 为绝对副本路径，`openWpf` 默认 false。`session.list`、`session.attach`、`session.close` 分别发现、附着和关闭会话。无窗口宿主空闲后可能退出，重新打开即可；连接 WPF 的宿主跟随窗口生命周期。

- `editor.operations` 列出当前桥接支持的操作名称。
- `graph.list` 默认列普通图，`includeCompound=true` 包含复合图；`graph.get` 传 `family`、`id`。
- `signal.list` 列信号，`signal.references` 传 `name`，查普通和复合图的角色节点引用。
- `resource.list` 列原生资源记录；`resource.references` 传 `key={domain,kind,subtype,id}`，可选 `direction`。目前索引文档依赖及 PlayerBP 挂载，不覆盖全部引用类型。
- `validation.run`、`backup.list`、`backup.get`、`backup.create` 操作当前副本；`backup.get` 传 `id`。`backup.restore` 要求 `id`、`preview`、`expectedRevision`、`requestId`。预演返回 `candidateRevision`、`scope` 和 `committed=false`。
- `assets.search` 可按 `type`、`query` 搜索版本数据和[可选本机清单](data.md#接入已有素材清单)，`limit` 为 1–1000。按 `source`、`localOnly` 和 `localTags` 区分来源。`hasPreview` 表示目录声明了预览。响应只含元数据和清单告警，不返回媒体文件。
- `editor.invoke` 传 `operation`、`arguments`；写操作需顶层 `expectedRevision` 和唯一 `requestId`。`editor.transaction` 接受 `changes` 数组、`expectedRevision`、`requestId` 和可选 `preview`，事务由宿主原子处理。
- `online.sessions` 和 `online.invoke` 只在 `--online` 下出现。后者要求 `pid`、`session` token、`operation`、可选 `arguments`。支持 `get`、`set`、`ui.open`、`ui.locate`、`validation.open/get/refresh/jump/close`、`graph.layout/undo/redo/comment.list/comment.create/comment.update/comment.delete/export/save`。

## 操作示例

以 `tools/call` 调用 `session.open`，其 `arguments` 可为 `{"levelPath":"C:\\work\\.miliastra\\123-copy\\123.gil","openWpf":false}`。取返回的 `data.session` 和 `revision`；之后调用 `graph.list`，参数 `{"session":"<会话>"}`。

预演图重命名：`editor.transaction` 参数为 `{"session":"<会话>","expectedRevision":"<SHA256>","requestId":"<唯一ID>","preview":true,"changes":[{"operation":"graph.rename","arguments":{"family":"20004","id":"1073741827","name":"新名称"}}]}`。确认后使用新的请求 ID、当前修订和 `preview=false` 提交。过期修订返回冲突，先重新读取；同请求 ID 的不同参数不可复用。

画布定位通过 `editor.invoke` 的 `operation="ui.locate"`、`arguments={"family":"20000","id":"...","nodeId":"..."}`；画布整理和保存使用 `graph.layout`、`graph.save`。这些操作需要已连接的 WPF。保存后检查返回修订及保存结果。

`editor.invoke` 支持节点、引脚、连线、变量、文件夹、资源移动、脚本正文、挂载、图注、校验和 UI 操作；完整名称见 `editor.operations`。`graph.export` 的 `arguments` 包含 `family`、`id` 和绝对 `destination`，后缀为 JSON、GIA 或 PNG；MCP 目标必须在本副本目录，不能覆盖已有文件。PNG 需要 WPF。`asset.import` 的 `arguments.packagePath` 必须指向本副本目录内的 GIA；导入需修订和请求 ID。`script.path` 和未列入白名单的原始宿主动作不通过 MCP 暴露。

可用操作按域列举如下；节点图、节点、资源编号均使用十进制字符串。写操作的完整参数由各自业务决定，无法识别或缺少参数时宿主返回错误。

| 域 | 操作 |
|---|---|
| 图 | `graph.get/create/rename/delete/replace/export/layout/undo/redo/save`，`graph.comment.list/create/update/delete` |
| 节点和连接 | `node.move/add/instantiate/replace/remove`，`pin.set/reset`，`edge.connect/disconnect`，`variable.add/replace/remove` |
| 目录和资源 | `folder.create/rename/move/delete`，`resource.move/replace/list/references`，`mount.set/apply`，`asset.import` |
| 信号和脚本 | `signal.list/references/apply`，`script.create/rename/write/delete` |
| 备份和校验 | `backup.list/get/create/restore`，`validation.run/open/get/refresh/jump/close` |
| 编辑器 | `ui.window/focus/selection/select/expand/collapse/open/locate`，`ui.canvas.get/select` |

会话、修订和备份只描述离线编辑状态；离线检查不能替代游戏试玩、服务器执行或在线保存验证。目录和链接检查会拒绝已存在的越界与链接，但同一 Windows 用户恶意并发替换文件的情况不构成完整系统级隔离。

素材检索可选读取 `WLA_SANDBOX_HOME/asset-sources.json`，其顶层仅配置 `image`、`ui_effect`、`sfx`、`music` 对应的本机绝对目录。调用者不能通过 MCP 参数指定搜索根；无配置时仍使用官方数据包。无效配置在结果的 warnings 中报告，不中断官方数据检索。预览文件路径是本机参考，不是千星客户端图片资源 ID。
