# 图像、特效与对象绑定

0.2.3 支持国服 `7.3.0.49816948`。WLA「数据与素材 → 图像与特效」和 MCP `visual.bindings` 使用同一份本机索引。可以按名称、分类、标签、编号、资源键、模型编号或路径检索。在详情中核对字段来源和本机预览的状态。

## 一次生成，离线查询

在插件仓库根目录完成[构建](../README.md#从源码构建)后，使用 PowerShell 7。以下命令假定已在 WLA 选择游戏目录。使用自定义插件数据目录时，替换 `$pluginHome`。也可独立指定游戏根目录和一个新索引文件。

```powershell
$pluginHome = "$env:APPDATA/com.wonderland.assistant/plugin-data/wla_miliastra_sandbox"
$gameRoot = (Get-Content -LiteralPath "$pluginHome/game-path.txt" -Raw).Trim()
$index = Join-Path $pluginHome 'visual-bindings.json'
./scripts/prepare-visual.ps1 -GameRoot $gameRoot -Destination $index -FetchConfig
```

只有显式传入 `-FetchConfig`，[脚本](../scripts/prepare-visual.ps1)才下载所需的 17 份配置。仓库固定为第三方 [AnimeGameData 的指定提交](https://github.com/DimbreathBot/AnimeGameData/tree/663f2f3ea151be236d223b7fc3860df101edfac4)。[国服配置](../profiles/cn.json)列出每个输入的相对路径和 SHA-256。准备好相同版本的 `ExcelBinOutput`、`BinOutput/Beyond` 和 `TextMap` 子目录后，可将最后一行替换为离线命令。

```powershell
./scripts/prepare-visual.ps1 -GameRoot $gameRoot -Destination $index -ConfigRoot $configRoot
```

所有输入使用本机绝对路径。目标文件必须位于输入目录之外，父目录已存在，文件尚未创建。复核时写到另一个文件，验证成功后再切换。独立 CLI 支持 `index-visual <gameRoot> <configRoot> <outputFile>` 和 `query-visual <indexFile>`。生成过程不需要手工素材清单、旧版本数据包、关卡或 Python。查询只读快照，游戏换版后需另行核对适配。

## 数据来源与编号

[绑定库](../libs/Miliastra.Assets/VisualBindings.cs)先核验[本机编辑器原件](editor-sources.md)，再读取 13 张配置表、2 张资源映射表和 2 份中文文本。条目身份由版本、类型、条目 ID 共同确定。同号的 UI 图片、图标或特效可能完全不同。资源键和路径哈希用十进制字符串保留 64 位精度。资源路径供追溯，客户端控件仍使用对应类型的条目 ID。

| 类型 | 本版条目 | 对应关系 |
|---|---:|---|
| `image` UI 图片 | 1,730 | [图片配置](https://github.com/DimbreathBot/AnimeGameData/blob/663f2f3ea151be236d223b7fc3860df101edfac4/ExcelBinOutput/BeyondCustomUIImageIconExcelConfigData.json)的资源编号关联[图片路径表](https://github.com/DimbreathBot/AnimeGameData/blob/663f2f3ea151be236d223b7fc3860df101edfac4/BinOutput/Beyond/10239658231003490456.json)。返回 PNG 路径、文件名、尺寸、GUID、资源键、中文分类及标签。显示名取自文件名 |
| `ui_effect` UI 特效 | 196 | [UI 特效配置](https://github.com/DimbreathBot/AnimeGameData/blob/663f2f3ea151be236d223b7fc3860df101edfac4/ExcelBinOutput/BeyondUIEffectExcelConfigData.json)的资源编号关联[预制体映射](https://github.com/DimbreathBot/AnimeGameData/blob/663f2f3ea151be236d223b7fc3860df101edfac4/BinOutput/Beyond/15629267163357694612.json)。只接收主表引用的特效预制体。排除 24 个控件和 1 个未引用的特效 |
| `icon` 图标 | 951 | `BeyondIcon` 提供类型、图标引用和部分分类。共 809 个不同引用，仅 20 条有中文名称。无名称时索引保留空值，界面标出路径名 |
| `effect` 关卡特效 | 3,569 | `BeyondEffect` 提供特效名、中文名称、标签、时长和缩略图引用。预览核对只涉及缩略图 |
| `object` 官方对象 | 3,341 | 按预制体编号和类型逐项对照本机编辑器，另核对能明确读取的 3,338 个模型编号。对象名称和图标由下述三张配置表补充 |

对象名称按优先顺序取自 `BeyondGadgetList`（3,157 条）、`BeyondNpcPrefabAppearance`（171 条）和 `BeyondOfficialEntity`（13 条）。图标有 3,160 条直接引用、171 条通过同组主外观继承、10 条无引用。已配置运行包时，查询还会对照包内图标、关卡特效及官方对象的条目和引用，并核对其中保存的名称。

例如 UI 特效 `10001001`「雷能量满值1」的资源编号为 `200001`，资源名为 `Eff_UI_Gcg_MaxEnergy_Electric`。UI 图片 `100001` 对应 `UI_UGC_CustomShape_Square`，尺寸 256 × 256，资源键为 `16415238974626962493`。

## 预览与版本分开核验

可选的 [本机预览检查](../libs/Miliastra.Assets/VisualPreviews.cs)读取 `asset-sources.json` 中的 `image`、`ui_effect` 与 `editor_images` 目录。UI 资源按条目编号和资源编号关联清单，核对预览文件 SHA-256。编辑器历史导出目录需包含 `image-manifest.csv` 和 `assets.bin/` 图片目录，按图标完整相对路径匹配，核对字节数和 CRC32。这里的 `assets.bin/` 是已有导出目录，不能传入游戏的同名包文件。

| 本机样本 | 通过清单核验 | 缺少预览 | 无对应图标字段 |
|---|---:|---:|---:|
| UI 图片 | 1,578 | 152 | 0 |
| UI 特效 | 196 | 0 | 0 |
| 图标 | 297 | 654 | 0 |
| 关卡特效缩略图 | 3,195 | 374 | 0 |
| 官方对象图标 | 2,735 | 596 | 10 |

计数按条目统计，多条记录可共用一张图。与旧图片清单相比，新索引多出 127 条道具、15 条造物、9 条人物和 1 条单色功能图标。这些条目可查原始引用和尺寸，目前未补入对应预览。预览通过表示与本机清单相符，无法据此断言 7.3 包内像素一致或客户端可实际播放。脚本不导出游戏媒体。
