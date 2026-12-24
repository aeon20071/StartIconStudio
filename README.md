# 开始菜单图标工作室（StartIconStudio）

一个用 **WinUI 3（Windows App SDK 1.8）+ C# / .NET 8** 写的开始菜单管理工具：把开始菜单里桌面程序的图标换掉、名字改掉、生成 Windows 推荐尺寸的多尺寸 `.ico`，顺手清理重复与卸载残留快捷方式，并支持整套**图标包一键替换**。

界面按 [设计 Windows 应用](https://learn.microsoft.com/zh-cn/windows/apps/design/) 与 WinUI 3 设计规范实现：Mica 材质、NavigationView 导航、Fluent 主题令牌、SelectorBar 分段筛选、ContentDialog 确认、Composition 实现的缓动动画、深色/浅色/跟随系统，全应用统一使用内嵌的 **HarmonyOS Sans SC** 字体（12/16 · 14/20 · 20/28 · 28/36 四档字阶）。

---

## 快速开始

不想编译的话，直接到 [Releases](https://github.com/aeon20071/StartIconStudio/releases) 下载 `StartIconStudio-<版本>-win-x64.zip`，解压后双击 `StartIconStudio.exe` 即可（自包含运行时，不需要装 .NET）。

双击仓库根目录的 **「开始菜单图标工作室.lnk」** 就能启动，不用进 `App\` 找 exe。

> 刚克隆下来时没有 `App\` 和这个 `.lnk`（都在 `.gitignore` 里），先构建一次：
> `pwsh -NoProfile -File .\tools\build.ps1`（需要 .NET 8 SDK），脚本会发布到 `App\` 并生成根目录快捷方式。

- 启动时会请求管理员权限（UAC）。要改「所有用户」开始菜单条目必须有管理员权限，与其每次手动右键「以管理员身份运行」，不如启动时一次到位。
- `App\` —— 自包含运行时（含 .NET 与 Windows App SDK，换机器直接拷走就能跑）
- 窗口尺寸按当前显示器工作区自动选一个够大的默认值，并记住上次的大小与最大化状态

## 功能

| 能力 | 说明 |
| --- | --- |
| 扫描开始菜单 | 当前用户 + 所有用户的 `.lnk`，实测 224 项（隐藏卸载/帮助类条目后显示 204 项） |
| 替换图标 | 支持 PNG / ICO / SVG / JPG / BMP / GIF / WebP，自动生成 **16/20/24/32/40/48/64/96/128/256** 十种尺寸的 `.ico` |
| 在线查找图标 | 在编辑框里点「在线查找图标」，按 exe 名 / 发行方 / 显示名自动搜：Iconify 聚合的 200+ 开源图标集（Simple Icons、Logos、Devicon、Skill Icons、Fluent…），点一下就能换 |
| 修改名称 | 就地重命名 `.lnk` 文件名，开始菜单立即显示新名字 |
| 图标包一键替换 | 选一个文件夹或 `.zip`，按 `pack.json` 规则或文件名自动匹配，一次换一整套 |
| 整理 | 自动找出不同位置重复的快捷方式与卸载残留入口，可逐条删除或一键清理（进回收站，可还原） |
| 真实像素预览 | 编辑器里按实际像素绘制 16/24/32/48/64 与 256（50%）效果，避免小尺寸糊成一团 |
| 内容安全区 | 可按原图比例居中适配或铺满画布，控制图标在系统网格里的留白 |
| 备份与还原 | 每次修改前备份原始 `.lnk` 字节，支持逐条还原 / 全部还原，并清理生成的图标文件 |
| 图标工坊 | 独立的图片 → 多尺寸 `.ico` 转换器，可勾选尺寸后导出 |
| 自定义数据目录 | 设置页可把图标 / 备份 / 记录整体迁到任意位置，留空恢复默认；路径可直接粘贴 |
| 命令行 | `--list` / `--apply` / `--revert` / `--pack`，便于批量处理与脚本化 |
| 单实例 | 重复启动只把已有窗口唤到前台 |

## 为什么只支持桌面程序（.lnk）

| 类型 | 能否原地替换 | 说明 |
| --- | --- | --- |
| 桌面 / Win32 / x86 / x64 程序 | 能 | 用 `IShellLink` + `IPersistFile` **就地改写原 `.lnk`**：改名 = 改文件名，换图标 = `SetIconLocation` 指向生成的 `.ico`。开始菜单仍是原来那一项，不会多出重复项 |
| 应用商店 / MSIX / UWP（AUMID） | 不能 | 图标与名称写在受包签名保护的清单里，位于 `C:\Program Files\WindowsApps`（TrustedInstaller 所有权 + 签名）。第三方程序无法原地改写；原条目也删不掉，只能额外建一个代理快捷方式，结果是**开始菜单出现同名两项** |

按使用要求（“不要出现重复两项，解决不了就不要显示”），本工具**不列出**应用商店 / MSIX / AUMID 条目，只管理桌面程序，因此列表里任何一个图标与名称的替换都是原地生效、不会产生重复。

## 图标包格式

图标包 = 一个文件夹（也可以直接打包成 `.zip`），里面放图片，根目录可选一个 `pack.json`：

```
我的图标包\
├── pack.json      # 可选
├── wechat.png
├── adobe.svg
└── code.png
```

```json
{
  "name": "我的图标包",
  "contentScale": 0.95,
  "sizes": [16, 20, 24, 32, 40, 48, 64, 96, 128, 256],
  "icons": [
    { "name": "微信", "file": "wechat.png" },
    { "name": "Adobe *", "file": "adobe.svg" },
    { "target": "WeChat.exe", "file": "wechat.png" },
    { "target": "C:\\Program Files\\App\\App.exe", "file": "code.png" }
  ]
}
```

匹配规则：

- `name` —— 匹配当前显示名或原始名，支持 `*` 与 `?` 通配（`Adobe *` 命中所有以 “Adobe ” 开头的条目）。
- `target` —— 可写完整路径，也可只写 exe 文件名；同一条规则里 `name` 与 `target` 同时存在时两者都要匹配。
- `folder` —— 可选，用于区分开始菜单里同名的多个条目（填所在文件夹名）。
- 一个应用只取第一条命中的规则；没被任何图片命中的条目保持原样。
- **没有 `pack.json` 时按文件名自动匹配**：`微信.png` 对应名为「微信」的条目，`WeChat.exe.png` 或 `WeChat.png` 对应目标为 `WeChat.exe` 的条目。

替换走的是和单条编辑完全相同的流程：每个快捷方式先备份，随时可在「备份与还原」里撤回；名称保持不变。

## 整理

「整理」页自动扫描当前用户与所有用户开始菜单下的全部 `.lnk`，给出两类可清理项：

- **重复快捷方式** —— 按 `目标 + 参数` 分组，同一程序出现多份时保留路径最短的一项，其余列为可删。文档类目标（`.txt` / `.chm` / `.pdf` / `.url` / `.md` 等）视为说明文件，不算重复。
- **卸载入口** —— 名称或目标 exe 命中 `卸载 / uninstall / unins / unwise / remove program / 添加或删除程序` 的条目，平时用不到，需要卸载时从「设置 → 应用」也能进。

删除前必须过一次醒目确认（红色警示 + 危险按钮 + 完整文件清单），删除走 `SHFileOperation` 进**回收站**，可直接还原；正在被自定义记录引用的快捷方式会被跳过并提示，避免破坏还原链。程序本体不受影响。

## 在线查找图标

编辑某一条目时点「在线查找图标」，面板会先用目标 exe 名自动搜一次（例如 `chrome.exe` → `chrome`），没命中就换「发行方」「显示名」再试：

- **数据源**：Iconify 公开接口（免注册、无 key），聚合 Simple Icons、Logos、Devicon、Skill Icons、Fluent、Tabler 等 200+ 开源图标集，返回 SVG，直接进现有光栅化管线生成多尺寸 `.ico`。
- **取图方式**：按图标集用 `/prefix.json?icons=a,b,c` **批量取**（一次一个集合，64 个候选通常十几个请求），不在页面上逐张点 `.svg`，避免被限流（429）。
- **去重**：不同集合里画法一样的同一个 logo 会被去掉，只留排序最靠前的那一张（品牌彩色集合优先），一屏里不堆“看起来一样”的图。
- **单色可换色**：原色 / 白色 / 黑色 / 冰蓝 / 暖橙；单色图标的 `currentColor` 在本地替换，缩略图按当前主题正文色渲染，深色主题下也看得清。
- **igoutu.cn / macosicons**：这两个站没有可用的开放接口（实测一律 403/404/405），所以做成「在网站中搜索」——按钮把当前关键词带过去打开站点；看中的图复制图片地址，回到面板点「粘贴链接」直接拉进来替换。
- 系统代理自动生效（读 `HTTPS_PROXY`，再读 Internet 选项里的注册表设置），公司/校园网走代理也能用。

## GitHub Actions

`.github/workflows/build.yml`：

- 推 `main` / 开 PR：只构建 + 上传工件（zip 保留 14 天），用来先看结果。
- 推 `v*` 标签：构建完成后自动 `gh release create`，把 `StartIconStudio-<版本>-win-x64.zip` 和 SHA256 一起发到 Release。

```powershell
git tag v1.1.0
git push origin v1.1.0     # 触发流水线，产出 Release
```

## 数据与安全

默认写入用户目录，删除即完全还原，也可以在设置页整体迁走：

```
%LOCALAPPDATA%\StartIconStudio\
├── settings.json   # 设置（主题、数据目录、窗口尺寸、上次的图标包…）
├── state.json      # 自定义记录（原名、原图标、当前路径、备份路径）
├── icons\          # 生成的 .ico
├── backups\        # 原始 .lnk 字节备份
├── cache\          # 图标解析缓存（可在设置里清空）
└── error.log       # 诊断日志（含 PERF 启动耗时）
```

设置数据目录后，只有 `settings.json` 和 `error.log` 留在上面这个引导目录，其余数据全部位于新位置；迁移是一次移动（旧位置不保留副本），被其它程序占用的文件会留在原处。

## 使用

1. 双击根目录的 `开始菜单图标工作室.lnk`，UAC 确认后启动（首次扫描约 3–9 秒，之后走缓存约 2–3 秒）。
2. 在「应用」页用搜索框或「全部 / 当前用户 / 所有用户 / 已自定义」定位程序 → 点「编辑」。
3. 填新名称、选一张图（或只改其中一项）→「应用」。已自定义的条目会在对话框里多出「还原为系统默认」。
4. 想反悔：「备份与还原」页 →「还原」，或一次「全部还原」。

### 命令行

```powershell
# 列出所有条目（* 表示已自定义）
App\StartIconStudio.exe --list

# 换图标 + 改名（--match 支持 .lnk 完整路径或唯一名称）
App\StartIconStudio.exe --apply --match "C:\Users\me\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Foo.lnk" `
    --icon "D:\art\foo.png" --name "Foo 图标版" --scale 0.9 --sizes 16,24,32,48,64,256

# 还原
App\StartIconStudio.exe --revert --match "C:\Users\me\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Foo 图标版.lnk"

# 图标包：先干跑看命中，再真正替换
App\StartIconStudio.exe --pack "D:\Icons\MyPack" --dry-run
App\StartIconStudio.exe --pack "D:\Icons\MyPack.zip"
```

退出码：`0` 成功，`1` 失败，`2` 未找到条目 / 图标包路径无效，`3` 需要管理员权限。

程序清单里声明了 `requireAdministrator`，所以在普通终端里执行上面这些命令也会先弹 UAC；批量处理建议直接在“以管理员身份运行”的终端里跑。

## 构建

需要 .NET SDK 8（或更高）与 Windows 10 1809+ 的 x64 环境：

```powershell
cd X:\Coder\C#\StartIconStudio
dotnet build src\StartIconStudio\StartIconStudio.csproj -c Debug
# 发布自包含版本到 App\ 并刷新根目录快捷方式
pwsh tools\build.ps1
```

依赖：`Microsoft.WindowsAppSDK 1.8`、`SkiaSharp`（PNG 编解码）、`Svg.Skia`（SVG 光栅化）。
缩放与 `.ico` 编解码（面积平均下采样、双线性放大、多帧 PNG/DIB 读写）为自行实现，避免第三方库在 alpha 预乘上的歧义。

字体：`Assets\Fonts\HarmonyOS_Sans_SC_{Regular,Medium,Bold,Light}.ttf`（HarmonyOS Sans，许可见同目录 `HarmonyOS_Sans_LICENSE.txt`）。
非打包 WinUI 应用里通过 `ms-appx:///Assets/Fonts/...#HarmonyOS Sans SC` 引用，并在 `Styles\Theme.xaml` 的 ThemeDictionaries 里覆盖 `ContentControlThemeFontFamily`，所以按钮、输入框、下拉框、导航等控件一并换字体。

## 项目结构

```
src\StartIconStudio\
├── App.xaml(.cs)              启动、主题、CLI 分发、单实例、诊断日志
├── MainWindow.xaml(.cs)       Mica、自绘标题栏、NavigationView、自适应窗口尺寸
├── app.manifest               requireAdministrator（启动即提权）
├── Styles\Theme.xaml          字体、间距、文字/卡片/胶囊/搜索框/危险按钮样式
├── Assets\Fonts\              HarmonyOS Sans SC（内嵌字体）
├── Helpers\                   Fluent 动画、转换器、BitmapImage 辅助、危险对话框着色
├── Models\                    StartApp / BackupRow / CleanupItem
├── Services\
│   ├── StartMenuScanner.cs    扫描用户/公共 .lnk（不含商店条目）
│   ├── ShortcutFile.cs        IShellLink 读写
│   ├── IconExtractor.cs       SHCreateItemFromParsingName + 磁盘缓存
│   ├── ImagePipeline.cs       主图解码、SVG 光栅化、缩放、PNG/ICO 编码
│   ├── IcoCodec.cs            多尺寸 ICO 读写
│   ├── CustomizationStore.cs  state.json、备份、图标落盘
│   ├── CustomizeService.cs    应用到开始菜单 / 还原
│   ├── CleanupService.cs      重复与卸载入口扫描、回收站删除
│   ├── IconPackService.cs     图标包解析（文件夹 / .zip / pack.json）与匹配
│   ├── IconSearchService.cs  在线图标搜索（Iconify 批量取图、缓存、换色）
│   ├── NetClient.cs           代理感知的 HttpClient
│   ├── AppPaths.cs            引导目录与可切换数据目录
│   ├── AppSettings.cs         设置持久化
│   ├── DataRootService.cs     数据目录迁移
│   ├── AppEvents.cs           跨页面“内容变了”通知
│   ├── CommandLine.cs         --list / --apply / --revert / --pack
│   └── ShellInterop.cs        窗口句柄、文件/文件夹选择器、提权、回收站、Shell 刷新
├── Views\                     AppsPage / CleanupPage / IconPackPage / IconStudioPage / BackupsPage / SettingsPage
└── Dialogs\
    ├── AppEditorDialog         编辑对话框（含在线查找图标面板）
    └── OnlineIconPicker        在线图标结果网格、换色、粘贴链接
tools\
├── build.ps1                  构建 + 发布到 App\ + 生成根目录快捷方式
└── make-ico.ps1               生成 app.ico（应用自身图标）
```

## 已知限制

- 只管理桌面程序；应用商店 / MSIX / AUMID 条目不显示（原因见上）。
- 在线图标搜索依赖 Iconify 公开接口；igoutu.cn / macosicons 没有开放 API，只能“在网站中搜索 + 粘贴图片链接”。
- 开始菜单里真实存在的同名 `.lnk`（例如同一程序在用户目录和它的子文件夹下各一份）会如实列出，第二行说明里附上所在文件夹以便区分。
- 修改图标后如果开始菜单仍显示旧图，可在设置页「刷新开始菜单显示」广播一次 Shell 通知。
- 图标包一键替换按“全部命中项”执行，暂不支持只应用选中行。
- 仅支持 x64 Windows；ARM64 需要在 csproj 改 `RuntimeIdentifier`。
