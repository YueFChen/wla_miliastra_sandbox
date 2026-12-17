# 回归测试

以下命令在插件仓库根目录的 PowerShell 7 中执行。构建步骤见 [README](../README.md)，接口见 [MCP](mcp.md)。只在本机提供样本和数据，避免提交关卡、脚本、游戏文件或私有目录。

## 无需启动游戏的检查

```powershell
pnpm typecheck
pnpm build:ui
cargo fmt --check
cargo clippy --locked --all-targets -- -D warnings
dotnet run --project tests/Data/Data.Tests.csproj -- --architecture
dotnet run --project tests/Data/Data.Tests.csproj -- --sources
python -B -X utf8 -m unittest discover -s tests/Pipeline
dotnet run --project tests/Protocol/Protocol.csproj
```

协议测试在当前用户下使用临时副本、命名管道和临时回环端口，验证关闭会话、路径限制、GIA 职业图和依赖、请求鉴权及取消。符号链接创建可能受本机权限限制，检查输出里的跳过标记。前端 [隔离样例](../tests/plugin/README.md) 使用模拟数据，适合核对页面排版和交互。真实插件安装另验。

上述架构测试检查引用方向、版本一致性和嵌入配置。Python 测试从合成样本生成表和节点，检查模型错配等错误。设好 `WLA_DATA_TEST_ROOT` 后重新运行协议测试，增加真实版本包和素材查询检查。完整数据回归另需可对照的 7.2、7.3 两份包，见[数据测试](data.md#本机回归)。对比时分别记录每类数量，避免把图标、图片、音效和音乐中的同号资源合并。

## 换版检查与组合重建

先按[换版流程](pipeline.md#一次重建运行包和两份索引)准备 `$gameRoot`、`$configRoot`、`$runtime` 和一份已核验的旧包 `$previousPack`。在仓库和输入目录以外指定尚未创建的 `$testRoot`。以下测试只读取现有输入，在新目录检查重建、差异摘要、版本不匹配、配置混用和重复写入。

```powershell
./tests/Pipeline/version.ps1 -GameRoot $gameRoot -ConfigRoot $configRoot -Baseline $previousPack -TestRoot $testRoot -Runtime $runtime
```

本机国服 7.3 验收使用同一提交的 24 个输入。在线获取和本机离线输入重建的四份运行表、音频索引与图像索引逐字节一致。对照 7.2 时，运行目录新增 1,208 条、移除 1 条、变更 264 条。节点单独比较有 89 条新收录、1 条移出，能确定的名称变化有 2 条。缺少可比字段的记录保留在详细报告内。与同版数据包对比时，所有变化项均为零。

协议检查同时核对宿主方法命名规则。用 `check_editor_sources.py` 对比 CLI 与无运行包的 MCP 检查结果，传 `--verify-rejection` 时还会在副本中模拟未适配版本、原件变化和清单摘要被改写。

## 原件与部署

仅设置 `WLA_TEST_GAME` 即可用 `--sources` 检查本机节点、预制体与模型。另设 `WLA_TEST_AUDIO_GAME` 才读取本机音频包，可用 `WLA_TEST_SFX` 对照音效条目。未设置实机参数时仅检查合成输入和路径限制。

在仓库根目录执行以下命令。两个测试根均使用全新目录。`--verify-rejection` 会在系统临时目录复制必要的输入子集，并在副本上测试植入额外文件、修改内容及同时更新本地清单的拒绝路径。

```powershell
$cliData = Join-Path $runtime 'Miliastra.Data.Cli.exe'
python -I -B -X utf8 tests/Integration/check_editor_sources.py --runtime $runtime --game-root $gameRoot --verify-rejection $preferredPack
./tests/Pipeline/binding.ps1 -GameRoot $gameRoot -HistoryPack $historyPack -PreferredPack $preferredPack -Cli $cliData -TestRoot $bindingRoot
./tests/Pipeline/setup.ps1 -GameRoot $gameRoot -DataPack $historyPack -NextDataPack $preferredPack -Runtime $runtime -TestRoot $setupRoot
```

新建独立 WLA 数据目录，第一次只传 `gamePath` 给 `environment.setup`，核对原件可查、当前包未就绪。使用历史包或首选包部署后再查 `data.sources`，三项比较均应为真。再次只传相同的游戏目录时应复用当前版本，保留先前的来源记录。

## 图像与特效

按[图像与特效说明](visual-bindings.md)生成 `$visualIndex`，将 `$configRoot` 设为相同的离线输入根。下面的 MCP 验收覆盖参数限制、损坏和缺失索引、无运行包查询、损坏运行包、全部 9,787 条记录的分页与类型隔离。数据测试还会独立重建索引、核对超出 JavaScript 安全整数范围的资源键并检查预览核验失败路径。

```powershell
python -I -B -X utf8 tests/Integration/check_visual_bindings.py --runtime $runtime --index $visualIndex --pack $preferredPack
$env:WLA_TEST_VISUAL_GAME = $gameRoot
$env:WLA_TEST_VISUAL_CONFIG = $configRoot
$env:WLA_TEST_VISUAL_DIR = $testRoot
$env:WLA_TEST_VISUAL_PACK = $preferredPack
dotnet run --project tests/Data/Data.Tests.csproj -- --sources
```

## 音频绑定

先按[索引说明](audio-bindings.md)生成 `$index`。在真实 MCP 下核对无索引、索引被改动、未配包和已配包的行为。单独设置以下环境变量后运行 `--sources`，可从原件再生成一次索引并核对指纹。不要把原始表、游戏包或生成的索引放进仓库。

```powershell
python -I -B -X utf8 tests/Integration/check_audio_bindings.py --runtime $runtime --index $index --pack $preferredPack
$env:WLA_TEST_BINDINGS_GAME = $gameRoot
$env:WLA_TEST_BINDINGS_EXCEL = $excelDir
$env:WLA_TEST_BINDINGS_DIR = $testRoot
$env:WLA_TEST_BINDINGS_PACK = $preferredPack
dotnet run --project tests/Data/Data.Tests.csproj -- --sources
```

7.3 本机测试覆盖两种同号资源、按事件或媒体编号查找、分页、原始音频片段完整性、额外候选、错误父级引用和索引篡改。固定提交下载与离线输入均生成同一份索引。独立核对 2,254 个事件的播放动作、声音或音轨、媒体编号、包名、位置、长度和内容摘要，结果一致。

## 原生测试

设置 `$runtime` 为发布目录、`$homeRoot` 为已通过环境部署的插件数据目录、`$source` 为一份数字文件名的非生产样本。需测试配套脚本时，将同版外部 Lua 放在关卡同级 `external_lua_file/`。测试通过可信本机入口另建副本，保留副本和测试日志供核查。

```powershell
& "$runtime/Miliastra.Data.Cli.exe" validate-supported "$homeRoot/data/current"
./tests/Integration/Invoke-SessionChecks.ps1 -Runtime $runtime -HomeRoot $homeRoot -Source $source
./tests/Integration/Invoke-SessionChecks.ps1 -Runtime $runtime -HomeRoot $homeRoot -Source $source -Canvas
```

画布测试前退出游戏和编辑器。带 `-Canvas` 时，脚本先用原生会话程序读取含有图像配置校验表的完整版本配置，核对本机编辑器 DLL 的兼容性。脚本随后核对会话复用、保存内容的校验、备份和事务预演，再创建一张实体图，写入 16 个新增服务端节点。带 `-Canvas` 时还会打开 WPF、定位节点、校验、保存、核对 PNG 摘要。随后关闭并重开，预演和执行恢复，核对所有初始文件哈希与来源 GIL。

## WLA 安装与交接

在独立的测试数据目录试装生成的本地包。将 `$cli` 指向已安装的 WLA，`$testRoot` 指向专用绝对路径。环境部署从本机读取游戏和已核验数据包，首次部署需留出编辑器副本空间。

```powershell
$id = 'wla_miliastra_sandbox'
& $cli --data-dir $testRoot plugins install "$PWD/target/$id-0.2.5-windows-x86_64.wplug" --yes
& $cli --data-dir $testRoot plugins enable $id --yes
$settings = @{gamePath=$gameRoot; dataPack=$pack} | ConvertTo-Json -Compress
& $cli --data-dir $testRoot plugins call $id environment.setup --input-json $settings --yes --timeout-ms 900000
& $cli --data-dir $testRoot plugins call $id environment.get --input-json '{}' --yes
```

核对返回的 `editorReady`、`dataReady` 和安装目录。通过 `./tests/Integration/Invoke-PluginChecks.ps1 -Cli $cli -DataRoot $testRoot -Source $source` 检查部署后的真实插件调用。使用已知包含节点的样本时，可追加 `-Canvas -Family $family -GraphId $graphId -NodeId $nodeId` 验证 WLA 打开和定位。用桌面入口建立关卡副本，依次检查会话、图列表、备份选择、恢复预演和素材查询。只在副本上测试写入。停用和重启后复核原有数据。

### 验证桌面工作台

在隔离安装中用已有实体图文件夹 1 的样本跑以下检查。`-LuaPath` 可以省略，此时读取关卡同级的 `external_lua_file`。传入 `-Workbench` 会在新副本中预演、新建和改名，校验备份、信号与资源引用、单图 JSON/GIA、整份导出与还原。另传 `-Canvas` 以及图族、图和节点编号可测试真实画布保存与 PNG 导出。

```powershell
./tests/Integration/Invoke-PluginChecks.ps1 -Cli $cli -DataRoot $testRoot -Source $source -LuaPath $luaRoot -Workbench
```

0.2.5 本地验收覆盖以下情形。

- 从完整资料目录部署到全新位置，缺索引和错误索引均被拒绝。在隔离目录锁定最后切换的图像索引，确认先前切换的文件恢复。再单独导入运行包并复用现有包，两份索引内容保持一致。
- 使用独立 Lua 的样本经 WLA 查询到 8 个信号和 3,461 条资源。导出后核对 GIL 与 36 个 Lua 文件，恢复后复核基底。另用原生命令行测试创建 16 个节点，检查定位、保存、PNG 与重新打开后的还原。

## 7.3 覆盖范围

- 0.2.1 使用 4,175 个本机输入，在全新 WLA 目录中只设置游戏路径即可查原件。两份已审 7.3 补充包生成的四张表均与首选包逐字节相同。测试包括重复部署、切换中断后的恢复、拒绝被修改的输入以及拒绝在游戏目录生成候选。音频对照范围见[原件核验](editor-sources.md#只读音频核对)。

- 四份本机样本合计 18 张普通图、12 张已挂载职业图、97 处图内信号引用。独立读取 GIL，比对 MCP 图记录、JSON 原生字节和 GIA 主图字节。职业图另测一次导入、重编号与挂载隔离。
- 一份含 36 个 Lua 文件的关卡离线校验为 10 项通过、19 项信息、6 项当次离线检查无法确认。原生测试完成 16 个节点的创建与保存，并在恢复后逐个核对 GIL、Lua 与工作副本清单。
- 图内引用不含脚本中的动态调用。主图字节相等不能证明所有依赖在游戏中都能导入。在线请求、账号会话、服务器实际执行和发布结果须在相应环境另外验收，本轮未执行。
