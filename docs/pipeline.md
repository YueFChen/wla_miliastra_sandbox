# 准备版本包

日常部署直接在 WLA 选择本机目录。已有安装自动复用已核验的数据，首次完整编辑还需补充包。直接绑定、查询和核对见[本机原件](editor-sources.md)。以下是补充包与独立候选的离线准备流程。

## 游戏更新后先检查版本

进入 WLA「数据与素材 → 本机原件」，点击「检查版本」，或通过 MCP 调用无参数的 `data.check_version`。无需打开关卡或安装补充包。若尚未在 WLA 保存游戏目录，可从源码构建后直接调用 CLI。

```powershell
$gameRoot = (Read-Host '游戏根目录').Trim('"')
$cli = './artifacts/runtime/Miliastra.Data.Cli.exe'
$result = & $cli check-version $gameRoot | ConvertFrom-Json
if ($LASTEXITCODE) { throw '无法运行版本检查' }
$result | Select-Object status, gameVersion, editorVersion, expectedEditorVersion, reason
```

命令成功表示已得到报告。自动化脚本须判断 `status`。接口不联网，不加载游戏或未知版本的编辑器代码。

| 状态 | 含义与处理 |
|---|---|
| `verified` | 本机游戏、编辑器版本和原件指纹与支持配置一致。用 `data.status` 另查运行包是否可用。已有正确数据时无需重建 |
| `versionChanged` | 游戏或编辑器版本已变化。保留旧包，待新版本映射、指纹和画布兼容性核验后再生成 |
| `sourceChanged` | 配置、清单或源文件校验失败。先检查更新是否完成和安装完整性，同号版本也可能有资源变化 |
| `notConfigured` | 未登记游戏目录。在 WLA 环境页配置，或通过 CLI 指定本机目录 |
| `unavailable` | 必要文件或目录缺失或无法读取，按 `reason` 排查后重试 |

## 一次重建运行包和两份索引

维护时使用 [prepare-version.ps1](../scripts/prepare-version.ps1)。需要已构建的运行时、PowerShell 7 和 Python 3.11+。脚本以[国服支持配置](../profiles/cn.json)为准，在生成前后核验本机来源，复用同一份 [AnimeGameData 固定提交](https://github.com/DimbreathBot/AnimeGameData/tree/663f2f3ea151be236d223b7fc3860df101edfac4) 的 24 个文件。所需输入为 20 张 Excel 表、两张资源映射和两份中文文本。无需历史 Git 数据、预览清单或全盘扫描图片。

```powershell
$pluginHome = "$env:APPDATA/com.wonderland.assistant/plugin-data/wla_miliastra_sandbox"
$gameRoot = (Get-Content -LiteralPath "$pluginHome/game-path.txt" -Raw).Trim()
$packs = "$env:LOCALAPPDATA/WLA/Packs"
[IO.Directory]::CreateDirectory($packs) | Out-Null
$next = Join-Path $packs ("CN-review-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$options = @{ GameRoot = $gameRoot; Destination = $next }
if (Test-Path -LiteralPath "$pluginHome/data/current/manifest.json") {
    $options.Baseline = "$pluginHome/data/current"
}
./scripts/prepare-version.ps1 @options -FetchConfig
```

只有显式传入 `-FetchConfig` 才下载 24 份配置。离线时将最后一行换成 `./scripts/prepare-version.ps1 @options -ConfigRoot $configRoot`，指定包含 `ExcelBinOutput`、`BinOutput/Beyond` 和 `TextMap` 的绝对目录。可用 `-Runtime` 和 `-Python` 另选运行目录与解释器。输出目录必须是源目录和仓库以外的新目录，且父目录已存在。请保留当前可用版本，避免把候选直接写进插件数据区。

| 新目录中的文件 | 用途 |
|---|---|
| `report.json` | 版本检查、输入与输出摘要、运行记录数、音频和图像覆盖、可选的基线摘要 |
| `pack/` | 只部署补充包时选择这个目录。包含四张表及来源记录 |
| `audio-bindings.json`、`visual-bindings.json` | 选择整套资料根目录时一并部署。也可按[音频](audio-bindings.md)或[图像](visual-bindings.md)说明独立更新 |
| `diff.json` | 仅指定 `-Baseline` 时生成。比较两份运行包的条目和节点定义，详情见[数据差异](data.md) |

自 0.2.5 起，用「环境与资料 → 选择数据包目录」选中 `$next`，再点「准备环境」即可导入整套资料。必须同时提供 `pack/` 和两份索引。部署会核对同版运行包与索引指纹，校验暂存副本后再切换。缺少任一项时停止，切换失败会按相反顺序恢复旧文件。只选择 `$next/pack` 或复用现有运行包时，已有索引保持原样。

只在所有核验通过后生成目标目录。此命令保留原有安装和基线，不自动切换版本，不提取图片或音频。与当前包对比可以验证重建是否一致，与上个版本对比可以定位新增、移除及变更。目录变化和节点定义的细分变化采用不同口径，不能相加。

## 单独准备补充包

使用 PowerShell 7。在插件仓库根目录完成[构建](../README.md#从源码构建)后，按输入来源选择以下一种方式。目标目录必须尚未创建，父目录需要可写。游戏目录、原始快照和玩家文件仅作输入。不要提交生成的数据包或输入。

```powershell
$packs = "$env:LOCALAPPDATA/WLA/Packs"
[IO.Directory]::CreateDirectory($packs) | Out-Null
$prepare = './scripts/prepare-data.ps1'
$version = '7.3.0.49816948'
```

## 从本机版本表准备

`$tables` 直接包含[四张表](data.md#文件与索引)。如果有同版编辑器原件，建议指定 `-EditorJson`。此时只取前三张表，并由 [BuildNodes.py](../tools/Data/inputs/BuildNodes.py) 读取本机节点文件和中文文本生成第四张表。

```powershell
& $prepare -Version $version -Tables $tables -Destination "$packs/CN-7.3-import"
$editorJson = Join-Path $gameRoot 'BeyondAssets/BeyondAssistEditor/Resource/Json'
& $prepare -Version $version -Tables $tables -EditorJson $editorJson -Destination "$packs/CN-7.3-editor"
```

## 从原始配置生成

`$excelRoot` 需要包含与当前映射相符的 `ExcelBinOutput/` 和 `TextMap/` 完整导出。`$prefabs` 指向官方预制体目录。[BuildCatalog.py](../tools/Data/inputs/BuildCatalog.py) 对照对象编号、类型和模型，生成三张目录表。第四张表可用 `-EditorJson` 重建，或用 `-NodeDefs` 传入已有文件。两个参数互斥。需要时可加 `-Python` 指定 Python 3.11+ 解释器。

```powershell
& $prepare -Version $version -ExcelRoot $excelRoot -OfficialPrefabs $prefabs -EditorJson $editorJson -Destination "$packs/CN-7.3-raw"
```

编辑器内的中文节点文件无法代替外部 Excel 配置导出。该映射只适用已审核的 7.3 输入。0.2.3 已用[固定提交](https://github.com/DimbreathBot/AnimeGameData/tree/663f2f3ea151be236d223b7fc3860df101edfac4)的 12 张 Excel 表、两份中文文本及本机节点、预制体原件跑通此流程。生成的四张表与首选包逐字节相同。所需的 Excel 表见 [Get-RawHashes](../scripts/prepare-data.ps1)。仅需[图像与特效索引](visual-bindings.md)时也可单独准备相应配置。

## 从历史快照初始化

完整检出中包含固定来源提交时，可离线提取历史输入。浅克隆缺少该提交时改用显式输入。常规本机生成无需 Git 历史或网络。

```powershell
& $prepare -Version $version -FromHistory -Destination "$packs/CN-7.3-history"
```

## 校验和切换

- 默认运行时位于 `artifacts/runtime`，自定义构建传 `-Runtime`。脚本在临时目录生成并验证独立候选，再移动到新目标。`source-record.json` 记录输入模式、文件指纹、生成器与 CLI 指纹，原件重建还记录相对文件名和哈希。请保留来源记录和独立快照。
- [国服配置](../profiles/cn.json) 将 7.3 版本绑定到两份完整指纹。首选编辑器重建版，旧快照仍可用。历史入口只接受历史指纹。同版的其他结果会被拒绝。对未适配版本可用 `-Tables` 生成 `supported=false` 的分析候选，供 CLI 的 `diff` 使用。
- 先用 `Miliastra.Data.Cli.exe validate-supported <候选目录>` 核对，再在「环境与资料」中选择版本包部署。部署会核对编辑器版本与清单，保留旧值以便失败时恢复。仅修改版本号不能完成适配。新版本需要重新核对原件、表映射、编辑器指纹、画布字段和[回归结果](verification.md)。
- 使用新目录分别执行 `tests/Pipeline/check.ps1 -Tables $tables -TestRoot $testRoot -Runtime $runtime` 和 `tests/Pipeline/setup.ps1 -GameRoot $gameRoot -DataPack $historyPack -NextDataPack $editorPack -Runtime $runtime -TestRoot $setupRoot`，可验证混合输入拒绝、重复部署、切换与回滚。
