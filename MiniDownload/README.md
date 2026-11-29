# 轻下载

Windows 10/11 x64 单窗口下载器，支持磁力链接、BT 种子文件和 HTTP/HTTPS 直链。粘贴链接或点 **选种子**，选择保存目录，点 **开始下载**。列表显示进度和速度，选中任务可以暂停、继续、打开目录或移出列表。移出任务会保留已下载的文件。

**用迅雷打开** 会把输入框里的链接或种子交给本机迅雷。请在迅雷窗口确认保存位置，并用自己的会员账号查看该任务的加速状态。程序会查找已注册的迅雷，也可以手动选择 `Thunder.exe`。从标准 Sandboxie 沙箱目录识别到的迅雷会通过 Sandboxie 启动。[迅雷会员与 Windows 客户端](https://www.xunlei.com/cn/download) · [Sandboxie 启动参数](https://sandboxie-plus.com/sandboxie/startcommandline/)

## 安装与使用

- **便携包**：完整解压 `MiniDownload-win-x64.zip`，双击其中的 `MiniDownload.exe`。保留旁边的 aria2 目录。
- **从仓库启动**：双击本目录的 `启动.cmd`。首次会下载并校验 aria2，使用 Windows 自带的 .NET Framework 编译器构建。以后可以直接打开程序。需要 .NET Framework 4.7.2 或更高版本。
- **恢复任务**：关闭窗口会保存未完成的任务，重开后可以继续。直链续传取决于服务器是否支持字节范围请求。种子和磁力任务支持 BT v1 及含 v1 信息的混合种子，速度取决于可连接的节点。已完成的任务在本次打开期间可见。
- **本地文件**：设置和任务队列在 `%LOCALAPPDATA%\MiniDownload`。aria2 在下载目录保存分块进度文件（`.aria2`）和恢复 BT 任务需要的哈希名种子。任务完成前请保留这些文件。

本地下载由 aria2 执行。迅雷开放平台的下载 SDK 使用开发者应用密钥，业务服务器据此申请登录令牌。公开文档列出的授权范围包括 HTTP/P2SP 加速和下载索引查询。[迅雷 SDK 介绍](https://open.xunlei.com/doc/download/guide/sdk-introduction) · [登录令牌文档](https://open.xunlei.com/doc/download/best-practices/login-token)

## 开发

在本目录用 PowerShell 执行：

```powershell
.\build.ps1
node .\test\transfers.mjs
```

构建产物位于 `dist\MiniDownload\`，同级生成可移动的 zip 包。离线构建可传入 `-EngineZip <官方压缩包路径>`。集成测试需要 Node.js 22+，会在 `dist\test-*` 生成临时文件，使用本机 HTTP 服务器、tracker 和做种进程核对下载结果和断点恢复，并在独立窗口验证添加任务和正常退出。检测到迅雷时还会检查交接参数。

下载引擎采用上游的 aria2 1.37.0 Windows x64 构建，校验值来自 WinGet 清单。便携包保留上游的许可文件。[aria2 源码与发行包](https://github.com/aria2/aria2/releases/tag/release-1.37.0) · [WinGet 校验值](https://github.com/microsoft/winget-pkgs/blob/master/manifests/a/aria2/aria2/1.37.0/aria2.aria2.installer.yaml) · [aria2 使用手册](https://aria2.github.io/manual/en/html/aria2c.html)
