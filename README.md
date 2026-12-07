# ConvenientRightClick

大概就是个右键轮盘工具

在桌面或资源管理器里按住鼠标右键向外拖动，唤出轮盘，松手执行指向的功能。
不拖过阈值就是普通右键菜单，两者互不干扰。

## 一、直接使用（不需要安装任何东西）

从 [Releases](../../releases) 下载 `ConvenientRightClick-v1.0.0-win-x64.zip`，
解压到**一个独立的空目录**，双击 `ConvenientRightClick.Runtime.exe`。

**不需要装 .NET、不需要联网、不需要任何脚本。** 运行时已经打进压缩包里了 ——
`release\` 里那 291 个 dll 中，270 个就是 .NET 6 运行时本身（WPF、coreclr、基础类库全套）。

- 双击 `ConvenientRightClick.Settings.exe` 调整外观与功能
- 卸载：运行 `ConvenientRightClick.Uninstaller.exe`（需要管理员权限，因为要清注册表项）

> **为什么必须解压到独立目录**：卸载器会用目录里的 `hash.txt` 核对内容。
> 如果解压进一个已经装着别的东西的文件夹，它会判定「目录里有不属于本程序的文件」
> 并拒绝删除 —— 这是为了避免误删你自己的文件。

## 二、从源码构建

**前置依赖：.NET 6 SDK（6.0.400 或更高）**

| 需要 | 说明 |
|---|---|
| .NET 6 **SDK** | 官方下载：https://dotnet.microsoft.com/download/dotnet/6.0 |
| Windows 10 / 11 x64 | 构建目标固定为 `win-x64` |

只装 .NET **Runtime** 是不够的：构建需要编译器（`csc.exe`）与 MSBuild，它们只在 SDK 里。
不确定装了哪个？运行 `dotnet --list-sdks`，能看到 `6.0.x` 就说明齐了。

装好之后：

```bat
src\ConvenientRightClick.Installer\build.bat
```

约 20 秒后产物在 `release\`（299 文件 / 192.5 MB），与 Releases 里发布的版本功能一致。

脚本会自己完成全部步骤：

1. 编译三个程序（Runtime / Settings / Uninstaller）
2. 把 .NET 6 运行时打进 `release\`（所以最终用户不用装）
3. 精简掉用不到的文件（调试符号、设计器程序集、多语言资源等）
4. 生成 `hash.txt` 清单（卸载器靠它判断目录归属）

缺少 SDK 时会明确告诉你缺什么、去哪里下载，而不是抛一句看不懂的命令行错误。

## 三、许可

[MIT](LICENSE)
