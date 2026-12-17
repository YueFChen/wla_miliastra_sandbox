# 本机版本数据

`Miliastra.Data.DataPack.Load(directory)` 在读取前校验 manifest 的 schema、固定四文件、逐文件 SHA-256、版本字段格式及整包摘要并解析基础索引；宿主固定要求 `7.3.0.49816948` 和已核验的整包指纹，`validate-supported` 执行同一检查。版本号是导入者的声明，哈希只能证明导入后内容未改变，不能单独证明来源或跨文件版本一致。数据包只能存放在本机，不能将游戏数据加入源码或发布。

运行目录为 `%WLA_SANDBOX_HOME%/data/current/`，直接包含 `manifest.json`、`BaseCatalog.pb`、`OfficialObjects.pb`、`EntityCatalog.tsv`、`node_defs.json`。CLI 不覆盖已有目录；先将匹配版三个目录表与对应节点定义复制到新暂存目录，再执行：

```
Miliastra.Data.Cli import <暂存目录> <新运行目录> 7.3.0.49816948
Miliastra.Data.Cli validate <运行目录>
Miliastra.Data.Cli validate-supported <运行目录>
Miliastra.Data.Cli diff <旧版目录> <新版目录>
Miliastra.Data.Cli search <运行目录> [type] [query]
```

分类 ID 不互通，`sfx`、`music`、`effect`、`icon`、`object`、`node_definition` 等分开搜索。对象图标引用是原始路径，不能保证本地存在或能预览；预览路径属于本机适配层。标签字段分别保留原始和扩展来源，缺少来源时为空。CLI `search-local <sfx|music|image> <目录> [查询]` 可按需读取独立本地音效库或 WLA 音乐、图片资源目录；素材不是随版本包安装。资源包标签视为扩展标签，来源路径和原生 ID 分开保存；`LocalCatalog.ResolvePreview` 在请求预览时核对路径留在指定根内、无符号链接和文件 SHA-256；`search-local` 只列目录，并不播放或校验媒体。音乐元数据包无音频。音效库是旧版 1997 条快照，不能推断覆盖 7.3 新音效。可选重建工具 `tools/Data/inputs/BuildCatalog.py` 需版本一致的原始 ExcelBinOutput、TextMap 和官方预制体，必须显式 `--output`；`GenerateChecks73.py <快照> <输出文件>` 只在有匹配快照时运行。不可在游戏目录写输出。

现有 7.2/7.3 本机表实测计数：音效 1997/2047、音乐 188/207、图标 658/951、特效 3195/3569、官方对象 2958/3341、节点定义 744/832。这些只是已导入输出表的计数，不能替代对输入来源与客户端行为的核对。



## 本机回归

`tests/Data/Data.Tests.csproj` 是离线可执行测试。设置 `WLA_DATA_TEST_ROOT` 为包含 `previous/` 和 `current/` 的目录，再运行 `dotnet run --project tests/Data/Data.Tests.csproj`，检查六个模块的项目引用白名单与无 WPF 目标、7.2/7.3 计数、哈希与版本拒绝、共享 wire 和合成关卡事务。`ValidationRow.cs` 归属 Workspace；画布因目标框架不同单向链接该低层源码，Workspace 不链接 Session 源码。可选 `WLA_TEST_SFX`、`WLA_TEST_MUSIC`、`WLA_TEST_IMAGES` 指向各自的本机目录，才执行媒体清单和首项预览哈希检查。可选 `WLA_TEST_LEVEL` 指向指定的样本 GIL，测试会复制到随机临时目录并复制同级 `external_lua_file`，验证诊断、已挂载图和信号保护、预演提交及完整恢复；附带 `WLA_TEST_GIA` 可验证资产包导入和恢复。测试不直接修改样本。图 GIA 依赖闭包导出以及真实 WPF 生命周期仍需独立验证。

## 接入已有素材清单

`Miliastra.Assets` 可单独使用。本机的可选配置文件为 `%WLA_SANDBOX_HOME%/asset-sources.json`，它与版本数据分别存放。以下路径仅作示例，应改为已有目录的绝对路径。未配置时只查版本包。

```json
{
  "sfx": "D:/Media/SoundEffects",
  "music": "D:/Media/MusicMetadata",
  "image": "D:/Media/UiImages"
}
```

| 类型 | 相对入口 | 能核验的内容 |
| --- | --- | --- |
| 音效 | `catalog.json` | 本机编号、名称、标签与可选 WAV 路径和摘要 |
| 音乐 | `catalogs/music.json` | 元数据、分类和标签，本机样例没有音轨 |
| 图片 | `catalogs/images.json` | 图片清单、用途标签和可选预览，与编辑器图标分别编目 |

通过 `assets.search` 使用组合查询。输入目录由本机配置控制，调用者只传类型、查询和上限。版本包确定当前已核验的编号与原始字段，手工记录补充本地名称和标签。仅有本地记录时不能据此推断客户端兼容性。预览存在标记只表示清单含引用，使用文件前仍须通过 `LocalCatalog.ResolvePreview` 校验。

## 测试命令

在插件仓库根目录执行，`$testData` 为包含 `previous` 与 `current` 的两版数据目录。选配变量分别指向上表中的目录和本机样本。仅使用你已核实的文件。

```powershell
dotnet build tools/Data/Data.csproj
$cli = 'tools/Data/bin/Debug/net10.0/Miliastra.Data.Cli.dll'
dotnet $cli validate-supported "$testData/current"
dotnet $cli search-local sfx "$sfxRoot" '环境'
dotnet $cli search-local music "$musicRoot" '辉闪驰行'
dotnet $cli search-local image "$imageRoot" '100001'
$env:WLA_DATA_TEST_ROOT = $testData
$env:WLA_TEST_LEVEL = $sampleGil
$env:WLA_TEST_GIA = $sampleGia
$env:WLA_TEST_SFX = $sfxRoot
$env:WLA_TEST_MUSIC = $musicRoot
$env:WLA_TEST_IMAGES = $imageRoot
dotnet run --project tests/Data/Data.Tests.csproj
```

`search-local` 按 ID、名称或扩展标签匹配。`diff` 比较已映射的分类、ID 和元数据。未映射的 protobuf 字段不参与比较。手工生成 7.3 包可运行 `scripts/prepare-data.ps1 -Destination <全新目录>`，使用同一提交的四份固定输入，并由发布的 CLI 导入和核对摘要。
