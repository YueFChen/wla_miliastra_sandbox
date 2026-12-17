# 音效与背景音乐绑定

0.2.2 支持国服 `7.3.0.49816948`。在 WLA「数据与素材 → 音频绑定」按类型、编号、名称或事件检索。展开「查看证据」可核对事件、动作、媒体编号、所在包、偏移、字节数和 SHA-256。此处展示上次生成并校验过的本地索引。搜索不会重新扫描游戏，也不提供播放、解码或媒体导出。

## 生成索引

在仓库根目录完成[本地构建](../README.md#从源码构建)后，使用 PowerShell 7。如果 WLA 使用自定义数据目录，把 `$pluginHome` 改为对应的插件数据目录。独立使用时直接指定游戏根目录和另一个输出文件。父目录必须存在，目标文件必须是尚未创建的本机绝对路径，且位于游戏和配置目录之外。

```powershell
$pluginHome = "$env:APPDATA/com.wonderland.assistant/plugin-data/wla_miliastra_sandbox"
$gameRoot = (Get-Content -LiteralPath "$pluginHome/game-path.txt" -Raw).Trim()
$index = Join-Path $pluginHome 'audio-bindings.json'
./scripts/prepare-audio.ps1 -GameRoot $gameRoot -Destination $index -FetchConfig
```

只有显式使用 `-FetchConfig` 时，[脚本](../scripts/prepare-audio.ps1)才从 GitHub 获取固定提交中的两张表。已有对应文件时可完全离线操作。将上例最后一行替换为以下命令，`$excelDir` 须直接包含两张表。

```powershell
./scripts/prepare-audio.ps1 -GameRoot $gameRoot -Destination $index -ExcelDirectory $excelDir
```

脚本调用数据 CLI 的 `index-audio <gameRoot> <excelDirectory> <outputFile>`，再用 `query-audio <indexFile>` 核对版本、摘要并读取第一页。脚本和 CLI 均拒绝覆盖已有索引。复核时先生成到另一个新文件，确认结果后再切换。保留本机索引即可查询，不需要继续保存配置表或另建音频库。

## 哪一步来自哪里

1. **资源编号和事件名称**来自第三方公开的 [BeyondAudioSFX](https://github.com/DimbreathBot/AnimeGameData/blob/663f2f3ea151be236d223b7fc3860df101edfac4/ExcelBinOutput/BeyondAudioSFXExcelConfigData.json) 与 [BeyondAudioMusicLib](https://github.com/DimbreathBot/AnimeGameData/blob/663f2f3ea151be236d223b7fc3860df101edfac4/ExcelBinOutput/BeyondAudioMusicLibExcelConfigData.json) 配置快照。两份原始文件的 SHA-256 和提交号均固定在[国服配置](../profiles/cn.json)。本版尚未从本机游戏中直接读出这两张配置。名称由可选的同版 `BaseCatalog.pb` 补充，无包时仍可按编号和事件查找。
2. **事件编号**由[绑定库](../libs/Miliastra.Assets/AudioBindings.cs)按小写 ASCII 事件名计算 32 位 FNV-1。参考 [Audiokinetic 的事件接口](https://github.com/audiokinetic/WwiseIncludes/blob/master/SDK/include/AK/SoundEngine/Common/AkSoundEngine.h)与 [wwiser 格式说明](https://github.com/bnnm/wwiser/blob/master/doc/WWISER.md)。对照本机事件对象后再追踪播放动作。
3. **媒体与播放路径**由[本机读取器](../libs/Miliastra.Assets/NativeAudioIndex.cs)读取 `YuanShen_Data/StreamingAssets/AudioAssets/BeyondUGC` 中的 24 个 PCK。音效沿播放动作指向声音对象，音乐沿播放动作指向音乐段和音轨。解析器按已核实的 Wwise 134 结构核对引用，再用包目录或音库内的 DIDX 定位到文件范围。检查完整 RIFF/WAVE 头、长度和内容哈希。曲目顺序、名称、时长和文件数量均不足以单独证明对应关系。
4. **完整性**由版本配置和索引校验保障。将各包按文件名以 `StringComparer.Ordinal` 排序，每行依次为文件名、制表符、小写 SHA-256 和 LF。对合并后的 UTF-8 字节再取 SHA-256。生成和查询都校验索引指纹。游戏换版后必须重新确认配置映射、实际包及索引，现有快照只说明其记录的版本。

## 使用编号

游戏资源以 **类型和资源编号** 一起确定。音乐和音效都可以有 `10001`。音乐对应「辉闪驰行」，音效对应「环境_震动」。关卡使用资源编号，事件、动作、音轨和媒体编号用于追溯，播放实例另有自己的标识。

| 状态 | 判定 |
|---|---|
| `bound` 已绑定 | 事件路径完整、包类型正确、唯一媒体位置与编号，且无事件哈希冲突 |
| `ambiguous` 存在歧义 | 路径完整且找到多个不同的候选 |
| `unresolved` 未解析 | 缺少候选、路径不完整、包类型不符或事件编号冲突 |

## 7.3 实测

- 2,047 条音效均绑定成功，1,828 条取自音库，219 条取自流式包。207 条音乐均经音乐段和音轨核对，各自对应一个不同的媒体。
- 旧试听清单中的 1,997 条音效，原始 WEM 的 SHA-256 全部一致。旧扫描中有 84 条在多个位置命中，按事件引用均能确定唯一位置。14 条中文名有变化。另有 50 条新音效没有旧试听条目，本次也已定位。
- 以上结果描述本机版本的播放引用。试听库的 WAV、AI 标签和音乐元数据仍按[清单覆盖率](asset-coverage.md)单独统计。音频索引无法反映游戏内混音、音量、总线处理或运行时播放结果。
