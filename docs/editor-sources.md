# 从本机安装核验节点、预制体和音频

0.2.1 支持国服游戏 `7.3.0` 和配套编辑器 `7.3.0.49816948`。在 WLA「环境与资料」选择游戏根目录并准备环境。进入「数据与素材 → 本机原件」核验来源。只查原件时无需关卡、补充包或 Python。

## 哪些字段能直接读取

| 字段 | 本版来源 | 核对结果 |
|---|---|---|
| 节点定义、中文名、原生键、图族和引脚 | 编辑器 `Resource/Json/Beyond/Node` 与 `Resource/Json/TextMap/CHS` | 832 条定义，951 个原生键 |
| 预制体编号、主体和类型 | 编辑器 `Resource/Json/Beyond/Official/OfficialPrefab` | 3,341 个预制体 |
| 模型编号 | 预制体内的明确关联 | 3,338 个可确定。其余 3 个在原件查询中返回 `null`，完整包沿用补充表里的默认值 |
| 对象名称与图标、基础目录 | 同版已核验的补充包 | 基础目录包含音效、音乐、图标和关卡特效等记录 |
| 试听、缩略图和扩展标签 | 可选[本机清单](data.md#接入已有素材清单) | 独立核对覆盖率，不能据此判定游戏内编号 |

在 WLA 或 [MCP](mcp.md) 调用 `data.sources` 读取来源和比对项。用 `sources.search` 查中文节点名或按模型编号查询对象。例如模型 `20001224` 可找到预制体 `10003001`。节点详情可传 `{"id":"337","source":"editor"}`，省略 `source` 时查运行包。

完整编辑需要同版补充包。已部署 0.2.0 数据的用户可直接重新准备环境。首次部署还要选择[补充包目录](pipeline.md)。部署在插件数据目录生成并核验四张表，将原件、补充包、生成包的摘要与合并前的对照结果写入 `data/current/source-record.json`。以后调用 `data.sources` 比较的是当前运行包。缺少运行包时，三个比对项都为 `null`。

## 独立使用

在仓库根目录运行以下 PowerShell 命令。`$gameRoot` 是含 `config.ini` 和 `beyond_pkg_version` 的本机游戏根目录，`$pack` 是已审补充包目录。使用本机绝对路径。`$destination` 必须位于输入目录之外，父目录已存在，目标尚未创建。

```powershell
$tool = './artifacts/runtime/Miliastra.Data.Cli.exe'
& $tool inspect-game $gameRoot
& $tool source-node $gameRoot 337
& $tool source-object $gameRoot 10003001
& $tool inspect-game $gameRoot $pack
& $tool bind-game $gameRoot $pack $destination
& $tool validate-supported $destination
```

前 3 条查询无需补充包。`bind-game` 只生成候选包，WLA 运行数据仍由环境部署管理。

## 版本与来源校验

[读取器](../libs/Miliastra.Data/EditorSources.cs)核对 `config.ini` 中的游戏和编辑器版本，再核对 `beyond_pkg_version` 的路径和文件 MD5。它还将实际文件集合的 SHA-256 与内置[国服版本配置](../profiles/cn.json)的 `editorSourceSha256` 比较。即使本机清单和原件一起被改动，也必须通过这一步。

7.3 共计 4,175 个输入，包括 `BeyondEditor.dll`、832 个节点文件、1 份中文文本和 3,341 个预制体文件。以游戏根目录为基准，按相对路径的序号顺序（`StringComparer.Ordinal`）排列。每行依次写入用 `/` 分隔的路径、制表符、原始文件的小写 SHA-256 十六进制串和 LF。对所有行的 UTF-8 字节计算 SHA-256。版本文件和包清单单独核验，不计入这组输入。

更新版本时先在隔离目录重新核实原件、字段含义与补充表，再更新版本配置并执行[回归测试](verification.md)。未知版本或摘要不符会停止绑定。

## 只读音频核对

0.2.2 起可用[音频绑定](audio-bindings.md)按事件查证曲目和音效的媒体位置。下文的独立内容扫描用于交叉比对，仅在手动运行 CLI 时扫描本机 `YuanShen_Data/StreamingAssets/AudioAssets/BeyondUGC` 下对应的音频包。可选的 `$sfxRoot` 是包含 `catalog.json` 的本机音效目录。

```powershell
& $tool inspect-audio $gameRoot
& $tool inspect-audio $gameRoot $sfxRoot
```

[核对工具](../libs/Miliastra.Assets/AudioSourceAudit.cs)分块扫描完整的 RIFF/WAVE 候选片段，分别统计音乐、音效库和流式媒体。提供清单时按 WEM 内容摘要比对非音乐片段。只输出统计，不导出媒体或分配资源编号。

本机 7.3 样本包含 24 个包，检测到 207 个不同的音乐片段。可供对照的 1,997 条音效均有命中，其中 84 条命中多个位置。7.3 基础目录另有 50 条音效缺少本机清单对照。片段数量相同不能证明音乐编号一一对应，音效命中也不能单独确定播放事件和资源编号的关系。
