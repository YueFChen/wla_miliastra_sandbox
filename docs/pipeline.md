# 准备版本包

日常部署直接在 WLA 选择本机目录。已有安装自动复用已核验的数据，首次完整编辑还需补充包。直接绑定、查询和核对见[本机原件](editor-sources.md)。以下是补充包与独立候选的离线准备流程。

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

编辑器内的中文节点文件无法代替外部 Excel 配置导出。该映射只适用已审核的 7.3 输入。0.2.3 已用[固定提交](https://github.com/DimbreathBot/AnimeGameData/tree/663f2f3ea151be236d223b7fc3860df101edfac4)的 12 张 Excel 表、两份中文文本及本机节点、预制体原件跑通此流程。生成的四张表与首选包逐字节相同。所需的 Excel 表见 [Get-RawHashes](../scripts/prepare-data.ps1)。[图像与特效索引](visual-bindings.md)只取自身需要的配置，和完整运行包分别生成。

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
