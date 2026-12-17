# 千星沙箱 · WLA Miliastra Sandbox

[Wonderland Assistant](https://github.com/YueFChen/Wonderland_Assistant) 的 Windows x64 插件，用于管理千星奇域关卡、离线编辑原生节点图、查看资源引用、校验内容、建立快照和恢复关卡。

插件 ID 为 `wla_miliastra_sandbox`。当前开发版本为 **0.2.5**，适配 **国服 7.3.0.49816948**。本项目由社区维护，与 miHoYo / HoYoverse 无隶属关系。

> **致谢**　感谢 [ThaiShangWangQing 和千星沙箱 Plus 的所有贡献者](https://github.com/ThaiShangWangQing/miliastra-sandbox-plus)。本项目直接从原项目 Fork，沿用其离线会话、关卡读写、原生画布增强与校验成果。保留 [原始提交历史](https://github.com/ThaiShangWangQing/miliastra-sandbox-plus/tree/4637f69eaa6d9d349f20aa5a9dbb39c4cb90c9c9)、[MIT 许可和版权声明](LICENSE) 与 [第三方声明](THIRD_PARTY_NOTICES.md)。重构前的 [本地 7.3 适配基线](https://github.com/YueFChen/wla_miliastra_sandbox/tree/0e37e41f1cd4c402d98f07e014010a71bf26e7f7) 可用于版本对照。

## 0.2.5 · 从一份副本开始

1. **准备环境**　在 Assistant 中安装本地构建的 `.wplug`，打开「千星沙箱 → 环境与资料」。已有同版环境可直接继续。首次完整编辑需选择国服游戏根目录和[数据包](docs/pipeline.md)。选择 `pack/` 可单独部署运行包，选择整套资料根目录会同时部署音频与图像索引。
2. **打开副本**　在「会话」选择 GIL。外部 Lua 与关卡分开存放时，另选同版 Lua 目录。点击「创建副本并打开」，进入后台会话。下次在「工作副本」按来源或编号筛选，点「后台打开」继续编辑。直接打开原路径会修改原件，请先核实目标。
3. **查图与引用**　在「关卡」按名称、图族或编号选图，查看磁盘中的节点、引脚数量和位置。「信号与资源引用」可查信号角色、文档依赖和 PlayerBP 挂载。动态 Lua 调用仍要结合脚本复核。
4. **修改与保存**　后台支持新建、重命名普通图。先预演，核对目标后勾选确认，点击「备份并提交」。需要修改节点或连线时，点「打开所选编辑器」，从工作台打开图或定位节点，在原生画布编辑。整理布局、撤销、重做作用于画布，点「保存到磁盘」后再复核。要回到后台修改，请先保存或放弃草稿，关闭画布会话并从副本列表重开。
5. **校验与恢复**　在「备份与校验」检查已保存的内容。需要恢复时先选择目标备份、预览还原，再确认执行。重新打开核对图、挂载和脚本。离线结果中的未核验项需在游戏中复核。
6. **导出**　选中已登记副本后，去「会话 → 导出当前副本」选择已有的输出父目录。沙箱在全新子目录中写入已保存的 GIL、存在的注释、日志设置及外部 Lua，校验后返回路径。单图导出在「关卡 → 导出图」。JSON 和 GIA 读取落盘记录，PNG 需要打开对应画布。

每个离线会话对应一个 GIL，不同副本可分别在后台打开。当前用户只能打开一个原生编辑器窗口。导出不会自动安装到游戏或发布。在线保存由游戏处理，避免离线并发修改同一存档。

## 换版检查和数据重建

游戏更新后，在「数据与素材 → 本机原件」点击「检查版本」，或用 MCP `data.check_version` 查看本机游戏、编辑器与当前支持版本。检查只读已配置的本机目录，无需关卡和运行包。

需要重建已适配的数据时，用[换版脚本](docs/pipeline.md#一次重建运行包和两份索引)一次生成运行包、音频和图像索引。传入旧包可同时生成差异报告。发现未知版本或原件不一致时停止生成，保留现用数据。

## 图像、特效与对象绑定

在「数据与素材 → 图像与特效」查询 UI 图片、UI 特效、图标、关卡特效和官方对象。国服 7.3 支持 9,787 条记录，包含 1,730 个图片 ID 的 PNG 路径、196 个 UI 特效 ID 的预制体路径，以及 3,341 个对象的名称来源。MCP 方法为 `visual.bindings`。

使用[图像索引脚本](docs/visual-bindings.md)从本机编辑器原件和固定版本的公开配置生成索引。可选历史预览清单单独核验。仓库不附带原始配置或媒体。

## 音频绑定

用[音频索引脚本](docs/audio-bindings.md)对照两张固定版本的公开配置表与本机游戏包。国服 7.3 实测能为 2,047 条音效和 207 条背景音乐定位媒体，无需已有的试听库。在「数据与素材 → 音频绑定」查看来源、按类型和编号检索，或通过 MCP 调用 `audio.bindings`。索引保存在本机，插件不附带音频或配置表。

## 从本机游戏目录读取节点和预制体

在「环境与资料」选择国服游戏根目录并准备环境。打开「数据与素材 → 本机原件」可直接核验来源、按中文名或编号查节点、按预制体或模型编号找对象。只读查询无需关卡、补充包、额外媒体库或 Python。

完整编辑仍需同版补充包提供对象名称、图标和基础目录。已部署 0.2.0 数据的用户重新准备环境即可复用现有包。部署会从本机重建节点定义、预制体主体、对象类型和可确认的模型编号，保存来源记录。详见[原件与补充包](docs/editor-sources.md)和[数据准备](docs/pipeline.md)。

## 从源码构建

插件仓库与 Core 分别使用独立 Git、Cargo 和 pnpm 工作区。请把本仓库放在 Core 检出的 `plugins/wla_miliastra_sandbox`，使用 Core 的 SDK、界面组件和打包工具。开发机需 Windows x64、Git、PowerShell 7、.NET 10 SDK、Rust MSVC 工具链，以及 Core 要求的 Node.js 和 pnpm。

在可写的开发目录中执行以下命令。已有 Core 检出时复用原目录。

```powershell
git clone https://github.com/YueFChen/Wonderland_Assistant.git
Set-Location Wonderland_Assistant
pnpm install --frozen-lockfile
git clone https://github.com/YueFChen/wla_miliastra_sandbox.git plugins/wla_miliastra_sandbox
Set-Location plugins/wla_miliastra_sandbox
pnpm install --frozen-lockfile
./scripts/build-runtime.ps1 -Package
$packs = "$env:LOCALAPPDATA/WLA/Packs"
[IO.Directory]::CreateDirectory($packs) | Out-Null
./scripts/prepare-data.ps1 -Version 7.3.0.49816948 -FromHistory -Destination "$packs/CN-7.3-history"
```

- 本地开发包输出到 `target/wla_miliastra_sandbox-0.2.5-windows-x86_64.wplug`，未签名。构建不会上传或推广版本。
- 首次构建使用 `artifacts/runtime`。再次构建时指定新目录，例如 `-Output ./artifacts/runtime-next`。使用同名参数对应的数据准备命令为 `-Runtime ./artifacts/runtime-next`。
- 例子使用完整 Git 历史进行离线初始化。日常可以用 `-Tables` 指定同版输入，加 `-EditorJson` 从本机重建节点。已有完整原始导出时还可生成目录表。参阅[三种准备方式](docs/pipeline.md)。仅离线表生成脚本使用 Python 3.11+。运行时绑定直接使用随包的 .NET CLI。
- 插件包不含游戏、完整编辑器、玩家数据或媒体库。开箱可读的目录条目并不保证已有本地试听或预览媒体。

## 能力与边界

| 入口 | 用途 |
|---|---|
| Assistant 工作区 | 环境部署、副本管理与导出、图目录和引用、普通图创建与改名、画布操作、校验、备份与还原、素材核对和版本对比 |
| 原生 WPF | 节点图编辑、节点定位、整理、富文本注释、撤销、导出和原生检查 |
| C# MCP | 通过同一应用服务在受限副本上执行查询与编辑 |
| 数据工具 | 版本包校验、差异比较、按类型检索、读取已有本地资源清单 |

通用知识检索由知识库插件提供。Lua 模拟运行交给独立模拟器。暂不依赖独立资源插件。

参阅 [模块与依赖](docs/architecture.md)、[版本数据](docs/data.md)、[MCP 操作](docs/mcp.md) 和 [回归测试](docs/verification.md)。
