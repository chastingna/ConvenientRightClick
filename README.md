# ConvenientRightClick

Windows 上的**右键拖拽径向轮盘**：在桌面或资源管理器里按住鼠标右键向外拖动，唤出半透明轮盘，
松手即执行指向的功能 —— 新建文件、运行程序、复制路径、打开设置，或者你自己配的二级子菜单。

- **两级扇区**：一级环 + 可展开的二级环（子菜单），两者半径互不重叠
- 每个扇区可配功能、图标、颜色、背景图；二级扇区可单独配色与配图
- **触发阈值可调**：不拖过阈值就是普通右键菜单，两者互不干扰
- 支持自定义快捷键录制（按任意组合键即录制）
- 自包含发布，目标机器**不需要安装 .NET**

## 下载与安装

从 [Releases](../../releases) 下载 `ConvenientRightClick-v1.0.0-win-x64.zip`，然后：

1. 解压到**一个独立的新目录**，例如 `D:\Apps\ConvenientRightClick`
2. 双击 `ConvenientRightClick.Runtime.exe` —— 托盘出现图标，轮盘生效
3. 双击 `ConvenientRightClick.Settings.exe` 调整外观与功能

> **为什么必须解压到独立目录**：卸载器会用目录里的 `hash.txt` 清单核对内容。
> 如果你把文件解压进一个已经装着别的东西的文件夹，它会判定「目录里有不属于本程序的文件」
> 并拒绝删除 —— 这是刻意的，避免误删你自己的文件。

不需要安装程序：整个文件夹可以改名、搬到别处，搬走之后开机自启会在下次运行时自动改指新位置。

## 用法

- 在桌面 / 资源管理器里**按住右键拖动超过阈值** → 轮盘出现 → 指向扇区 → 松开执行
- 没超过阈值 = 普通右键菜单，不受影响
- 托盘图标右键：暂停 / 恢复接管、打开设置、重载配置、退出

设置界面改完点「保存并应用」，运行时自动热重载，不用重启。

## 卸载

运行 `ConvenientRightClick.Uninstaller.exe`（需要管理员权限，因为要清注册表项）。
它会删除：数据目录、注册表项、开机自启项、`%TEMP%` 残留（含单文件解压缓存），以及程序目录本身。

程序目录在点「确认」时就已经删掉了 —— 卸载器会把自己复制到 `%TEMP%` 再执行删除
（NSIS / Inno Setup 的做法），所以那个目录当时没有任何文件被占用。

如果目录里的内容与 `hash.txt` 清单不一致（你放了别的东西进去），它会列出差异让你选：
整目录删除 / 只删本程序文件（保留你的东西）/ 停止删除。

## 从源码构建

需要 **.NET 6 SDK** 与 Windows。

```bat
build.bat Release publish
```

产物在 `release\`。发布脚本会在 trim 之后自动生成 `hash.txt`（卸载器靠它判断目录归属），
并自校验一次摘要；清单生成失败会让构建中断。

跑测试：

```powershell
.\debug\uninstaller-safety.ps1    # 卸载器的安全边界（21 项断言）
.\debug\uninstaller-e2e.ps1       # 卸载全流程（真跑真删，但只在 %TEMP% 沙箱里）
```

打发布包：

```powershell
.\debug\make-release.ps1          # 生成 dist\ConvenientRightClick-v<版本>-win-x64.zip
```

## 目录结构

| 路径 | 内容 |
|---|---|
| `src\ConvenientRightClick.Core` | 几何、模型、渲染、持久化、动作执行 |
| `src\ConvenientRightClick.Contracts` | 跨进程约定 |
| `src\ConvenientRightClick.Runtime` | 常驻运行时：鼠标钩子、轮盘窗口、托盘 |
| `src\ConvenientRightClick.Settings` | WPF 设置界面 |
| `src\ConvenientRightClick.Uninstaller` | 卸载器（单文件发布，自暂存到 `%TEMP%` 后删除安装目录） |
| `debug\` | 构建与验证脚本（历次调试的截图与临时工程不入库） |
| `dev-notes\` | 设计笔记 |

## 已知限制

- 体积约 192 MB（WPF 不支持裁剪，自包含框架与单文件卸载器占大头）
- 非管理员运行无法作用于高权限程序（任务管理器等）
- 全局鼠标钩子可能被杀软关注，需要把它加白名单
- Win10 只在逻辑上保证兼容，未在实体机实测

## 许可

[MIT](LICENSE)
