# 中转站状态

在 Codex++ 标题栏查看当前供应商、模型和请求阶段，并打开独立的余额、倍率与用量悬浮窗。

## 功能

- 标题栏用灰、蓝、黄、绿、红五种状态点显示空闲、发送请求、等待首字、生成和报错。
- 请求耗时区分发送与等待首字两个阶段，按秒递增。
- 鼠标移入标题栏标签时按当前标签与 Codex 窗口位置打开悬浮窗，窗口贴合标签下方并与 Codex 左侧对齐。
- 点击标签或窗口关闭键右侧的图钉可固定悬浮窗，固定时图钉高亮。再次点击图钉可解除固定，再次点击标签可关闭固定的窗口。未固定时鼠标离开标签和悬浮窗后自动关闭。
- 设置中可启用界面缓存，保留窗口和已加载数据以加快再次打开。
- 界面缓存仅在所属 Codex 页面存活时保留。页面关闭、后台输入断开或父进程退出时清理窗口及其 WebView2 子进程，避免重启时残留。
- 悬浮窗支持拖动、缩放、深浅主题和位置与尺寸记忆。
- `供应商` 页从网关自动读取供应商分组，并显示余额、倍率与当前供应商。
- `统计`、`请求` 复用 Codex++ 的用量界面。
- New API 令牌使用 Windows DPAPI 仅对当前 Windows 用户加密保存。
- 余额和倍率结果缓存 30 分钟；重新打开悬浮窗时仅刷新过期项目。

## 安装

在 Codex++ 管理器的「拓展 → 社区拓展」搜索 `relay-station-status` 并安装，或者从
[Releases](https://github.com/sueenthear/codexpp-relay-station-status/releases) 下载
对应版本的 zip，解压到 Codex++ 的用户拓展目录。

## 数据与权限

拓展只读取本地 Codex++ 网关配置，并请求已配置中转站的计费和模型目录接口。
New API 访问令牌保存在 Codex++ 拓展数据目录，使用 Windows DPAPI 加密，不写入仓库。

## 构建

原生悬浮窗需要 Windows 自带的 .NET Framework 4.x 编译器：

```powershell
.\build-window.ps1
```

用量页的源文件来自 Codex++ 2.9.0；重新构建需要该版本源码及 Node.js 依赖：

```powershell
.\build-usage.ps1
```

## 许可

本项目按 GNU Affero General Public License v3.0 发布。用量界面基于
[Codex++](https://github.com/BigPizzaV3/CodexPlusPlus) 2.9.0，原项目同样使用 AGPL-3.0。
