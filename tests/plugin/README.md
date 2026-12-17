# 隔离 UI mock

在插件根目录运行 `pnpm build:ui` 后，运行 `python -m http.server 48489 --bind 127.0.0.1`，打开 `http://127.0.0.1:48489/tests/plugin/mock.html`。该页面提供本地 mock Bridge 和示例会话，所有按钮只返回合成数据，不访问 Core、游戏或用户文件。缩放浏览器检查窄屏，选择示例会话后可查看图、校验与备份。测试后停止 HTTP 服务。
