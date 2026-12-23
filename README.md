# Macherll 低内存服务控制台 (OpenJ9 JDK 8)

基于 **IBM Semeru Runtime (Eclipse OpenJ9) JDK 8 + 多 JVM 共享类缓存 (`-Xshareclasses`)** 的轻量级 Windows 原生桌面控制面板，用于在本地同时启动多个 Spring Boot 后端服务给前端联调，内存占用可降至 IDEA 原生 HotSpot 的 **1/4 ~ 1/5**。

## 核心特点

- **超低内存**：多服务共享同一份 Spring/MyBatis/Netty 类缓存与 AOT 编译代码，单服务独占内存约 **180 ~ 290 MB**，且闲置 60 秒后自动压缩归还内存给系统。
- **开箱即用**：Release 压缩包已内置免安装 OpenJ9 JDK 8，不改动系统环境变量，不影响 IDEA 原有 JDK。
- **多工作区 & 自定义命名**：支持选择任意代码根目录、自定义工作区名称、随时切换工作区，并支持一键自定义控制台名称（点顶部 `✏ 改名`）。
- **零侵入热更新**：直接加载各项目 `vboot-*/target/classes` 与本地 Maven 仓库依赖，无需打 fat jar；改代码后在 IDEA 按 `Ctrl+F9` 编译再点「重启」，或直接点「编译重启」。
- **一键放行防火墙**：内置 `🛡 放行防火墙` 按钮，解决首次启动局域网前端无法访问的问题。
- **内置实时日志**：底部支持按服务切换日志、关键字过滤、自动滚底和外部记事本打开。

## 快速使用（推荐直接下载 Release 免安装版）

1. 打开右侧 **[Releases](https://github.com/macherll/macherll-dev-panel/releases/latest)**，下载 `MacherllPanel-win-x64-v1.0.0.zip` 并解压到任意目录。
2. 双击 **`MacherllPanel.exe`** 打开控制面板。
3. 点击顶部 **`📂 选择工作区`**，选择你电脑上存放后端项目的根目录（如 `D:\IdeaProjects`），给它起个名字；也可以点 **`✏ 改名`** 改成自己的名字。
4. **首次使用必做**：点击工具栏的 **`🛡 放行防火墙`**（弹出 UAC 点「是」），允许局域网前端访问本机 OpenJ9 进程。
5. 勾选需要启动的服务，点击 **`▶ 启动选中`** 或 **`⚡ 一键启常用6个(API)`** 即可。

> 关闭控制面板**不会**停掉已在后台运行的服务，日常用完直接关窗即可（面板本身零常驻占用）。

## 命令行用法

也可以在解压目录通过 `macherll.cmd` 命令行操作：

```powershell
.\macherll.cmd start order storage oms
.\macherll.cmd start api
.\macherll.cmd status
.\macherll.cmd restart order -Rebuild
.\macherll.cmd logs order -Follow
.\macherll.cmd stop all
```

## 自行编译（可选）

本工具使用 Windows 自带 `.NET Framework 4.x` (`csc.exe`) 编译，无需安装 Visual Studio 或 Node/Electron，双击 `build.cmd` 即可生成 `MacherllPanel.exe`。