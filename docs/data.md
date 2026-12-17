# 本机版本数据

`Miliastra.Data` 读取版本数据，`Miliastra.Assets` 在此基础上接入可选的本机素材。两个库与 CLI 都能脱离 WLA、WPF 和关卡运行。使用方式见[准备版本包](pipeline.md)。

## 从游戏目录读取

设置本机游戏路径后，可直接读取编辑器原件。完整环境部署以本机原件和已审补充包生成版本包，附带 `source-record.json`，记录本机来源、补充包、目标包三个摘要。详见[原件核验和音频检查](editor-sources.md)。可选资源清单及其 AI 标签不会进入原生定义。

## 文件与索引

`%WLA_SANDBOX_HOME%/data/current/` 内的 `manifest.json` 列出四份输入的 SHA-256 与整包摘要。`DataPack.Load` 校验清单、版本格式、文件集合和摘要，允许分析候选包。宿主用 `LoadSupported` 额外核对版本与整包指纹。来源声明与数据一致性需要独立核对。

| 表 | 用途 |
|---|---|
| `BaseCatalog.pb` | 音效、背景音乐、分类、图标、关卡特效等 |
| `EntityCatalog.tsv`、`OfficialObjects.pb` | 官方对象和预制体关联 |
| `node_defs.json` | 节点名称、图族、原生键与引脚 |

用版本、类型和编号一起确定记录。相同编号可能属于多个分类。7.2 和 7.3 本机快照的计数如下。

| 版本 | 音效 | 音乐 | 图标 | 关卡特效 | 官方对象 | 节点 |
|---|---:|---:|---:|---:|---:|---:|
| 7.2.0.49085326 | 1997 | 188 | 658 | 3195 | 2958 | 744 |
| 7.3.0.49816948 | 2047 | 207 | 951 | 3569 | 3341 | 832 |

```powershell
$tool = './artifacts/runtime/Miliastra.Data.Cli.exe'
& $tool validate $before
& $tool validate-supported $current
& $tool search $current node_definition '存档'
& $tool node $current 4561
& $tool diff $before $current > ./changes.json
```

差异报告覆盖已映射的资源字段和[节点定义](node-diff.md)。用 CLI 的完整报告查看增删明细。在 WLA 直接选择基线目录可查看摘要。

## 图像与特效

`visual.bindings` 读取[五类资源索引](visual-bindings.md)。该索引可独立生成，其中的图片和 UI 特效与原有运行包条目按类型区分。运行包、音频和图像索引的计数有交集，不能相加作为资源总数。可在下方配置中另加 `editor_images` 指向已有的编辑器图片导出目录。

## 音频绑定

可以独立[建立音频索引](audio-bindings.md)。`audio.bindings` 查的是已验证的事件与媒体对应关系。`assets.audit` 核对的是本机已有的试听、预览和元数据。一个音效可以已确定媒体位置，同时仍缺少试听 WAV。

## 接入已有素材清单

在 `%WLA_SANDBOX_HOME%/asset-sources.json` 中按需填写本机绝对路径。版本包更新不覆盖此文件。未配置时仍可查版本包。

```json
{
  "sfx": "D:/Media/SoundEffects",
  "music": "D:/Media/MusicMetadata",
  "image": "D:/Media/UiImages",
  "ui_effect": "D:/Media/UiEffects"
}
```

| 类型 | 相对入口 | 内容 |
|---|---|---|
| `sfx` | `catalog.json` | 音效名称、标签和可选 WAV 预览 |
| `music` | `catalogs/music.json` | 背景音乐元数据、分类和标签 |
| `image` | `catalogs/images.json` | UI 图片与预览 |
| `ui_effect` | `catalogs/effects.json` | UI 特效条目与缩略图 |

```powershell
& $tool search-local sfx $sfxRoot '环境'
& $tool search-local image $imageRoot '100001'
& $tool search-local ui_effect $uiEffectRoot
& $tool audit $current $config --verify > ./coverage.json
```

`search-local` 按 ID、名称或扩展标签搜索单个清单。`assets.search` 组合本机和版本数据。`audit` 核对清单及版本表，`--verify` 还会核验实际预览文件的哈希。详见[覆盖规则](asset-coverage.md)。不要把本机媒体路径写入客户端资源字段。

## 本机回归

`WLA_DATA_TEST_ROOT` 指向含有 `previous/`（7.2）和 `current/`（7.3）的目录。素材参数为可选，只对提供的本机基线目录做计数和预览抽验。可选 `WLA_TEST_LEVEL` 为样本 GIL，测试复制到临时目录并带上同级 `external_lua_file`。提供 `WLA_TEST_GIA` 时增加资产包导入与恢复。

```powershell
$env:WLA_DATA_TEST_ROOT = $testData
$env:WLA_TEST_SFX = $sfxRoot
$env:WLA_TEST_MUSIC = $musicRoot
$env:WLA_TEST_IMAGES = $imageRoot
$env:WLA_TEST_UI_EFFECTS = $uiEffectRoot
dotnet run --project tests/Data/Data.Tests.csproj
dotnet run --project tests/Protocol/Protocol.csproj
```

更多检查见[回归测试](verification.md)。
