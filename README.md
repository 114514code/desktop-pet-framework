# DSH 桌宠 · 独立桌面版

一个可在 Windows 桌面上**独立运行**的 Q 版桌宠框架：Node、Electron、插件及其依赖全部随包附带，解压后双击 `dsh-pet.exe` 即可使用，不依赖 DSH、Node 或全局安装的 Electron。

> 基于 `dsh-pet 0.4.9` 并集成本地增强：角色独立文件夹、单托盘控制台、形象包导入与自动切换、配图按角色隔离、AI 设置、桌面窗口数据本地化等。内置示例角色 **莉莉**（16 段动画 + 9 张配图），同时保留内置的「蓝毛小女仆」素材（默认隐藏，可随时切换）。

## 功能

- **桌面小窗**：透明背景动画桌宠，支持点击互动、拖拽悬空、抛掷、物理碰撞、屏幕边缘反弹
- **单托盘控制台**：启动/停止/重启、切换形象、导入形象包、AI 设置、观察者、开机自启；只保留一个托盘图标
- **多角色**：每个角色一个独立文件夹（配置、动画、配图、头像/立绘），控制台和托盘均可切换；选中角色显示在桌面，其余隐藏
- **形象包导入**：拖入 zip 或点「导入形象包…」；自动校验、备份旧文件、整理到 `pet\<角色名>\` 并切换到新角色
- **AI 能力**：角色对话、定时碎碎念、根据配图池自动插图（每个角色只用自己的配图，不会借用其他角色的图）
- **观察者**：检测当前前台软件并在桌宠旁说一句（可配置轮询、分类、敏感词过滤；默认跟随莉莉）
- **开机自启**：控制台勾选「开机自启」即可注册计划任务（可能需要 UAC）

## 目录结构

```
DSH-Pet-Desktop/
├─ dsh-pet.exe                         控制台（启动/停止/重启/切换形象/AI 设置/导入形象包）
├─ pet-settings.cmd                    「AI 设置」外部入口（托盘菜单/插件调用）
├─ README.md                           本使用文档
├─ .gitignore                          忽略运行期日志、缓存、密钥、备份
├─ node/node.exe                       Node.js 24.15.0 运行时
├─ electron/                           Electron 43.3.0（桌面小窗 + AI 设置窗口）
├─ plugin/
│  ├─ dsh-pet/                         dsh-pet 0.4.9 插件（已含本地补丁）
│  └─ node_modules/                    插件运行依赖（openai / Anthropic SDK / zod 等）
├─ pet-settings/main.js                AI 设置窗口入口
├─ pet-watch/                          观察者
│  ├─ pet-watch.mjs
│  ├─ config.json                      轮询/分类/敏感词配置（默认 petId = 莉莉，API Key 留空）
│  └─ window-info.ps1                  前台窗口探测脚本（PowerShell）
├─ pet-center/dsh-pet.ico              控制台图标
├─ dsh-pet-standalone-home/dsh-pet/    用户数据目录
│  ├─ main-config.jsonc                全局设置（托盘开关、物理、字体、AI 开关等）
│  ├─ pet/<角色名>/                    角色独立文件夹（内置示例：莉莉/）
│  ├─ logs.txt                         插件日志（运行后生成）
│  ├─ standalone-ai.json               AI 设置与 API Key（首次在设置窗口保存后生成，不入库）
│  └─ electron-profile/                桌面小窗 Electron 数据（运行后生成）
├─ docs/
│  ├─ 外部依赖清单.md                  运行所需 Windows 组件与版本
│  ├─ 角色形象制作提示词.md            制作新角色动画的通用提示词与规格
│  ├─ 莉莉形象提示词.md                示例角色的动画提示词
│  └─ 莉莉配图提示词.md                示例角色的配图提示词
└─ source/console/                     控制台 C# 源码与编译说明
```

## 本包与官方 dsh-pet 0.4.9 的差异（本地增强）

这个压缩包不是官方 dsh-pet 的原样分发，而是**独立桌面运行版 + 本地改动**：

- **完全自包含**：Node 24.15.0、Electron 43.3.0、插件 0.4.9 与全部 NPM 依赖都在包内；控制台所有路径以自身所在目录为根，不再读写 DSH 的 `harness` 目录或旧版 `%APPDATA%` 数据。
- **角色独立文件夹**：插件新增 `petPackDirs` 扫描 `pet\<角色名>\<角色名>-config.jsonc`，配置、动画、配图、头像、立绘都放在该角色文件夹内；导入器会把旧式平铺包自动整理成新结构。
- **配图隔离**：`memeDirsFor` 对非 main 角色只认自己的 `pet\<角色名>\<角色名>-memes\`，不再回退到蓝毛女仆的内置表情包；没有配图就不生成配图。
- **单托盘合并**：`main-config.jsonc` 中 `trayEnabled: false` 关闭插件自带托盘，由控制台单托盘统一提供启动/停止/切换形象/AI 设置/观察者菜单。
- **Electron 数据本地化**：桌面小窗 helper 启动参数新增 `--user-data-dir=<DSH_HOME>\dsh-pet\electron-profile`，不再写 `%APPDATA%\dsh-pet-electron-helper`。
- **音频处理**：启动参数带 `--disable-features=AudioServiceOutOfProcess`，避免音频服务进程问题。
- **设置入口**：插件通过环境变量 `DSH_PET_SETTINGS_LAUNCHER` 调用包内 `pet-settings.cmd`，不再硬编码外部路径。
- **内置示例角色**：莉莉（16 段动画 + 9 张配图，默认显示在桌面）；蓝毛小女仆素材仍在 `main-config.jsonc` 中（默认 `display: "none"`，可随时切回）。
- **控制台增强**：形象切换下拉框、`--list-pets` / `--switch-pet` / `--install-pack` 等命令行、导入后自动切换、ACL 权限收紧、`--status` 状态输出、开机自启计划任务。

## 运行要求

| 项目 | 要求 |
|---|---|
| 系统 | Windows 10 / 11 x64（有图形桌面） |
| .NET | .NET Framework 4.x（Windows 10/11 自带；控制台 exe 使用 `System.Web.Extensions` 等） |
| PowerShell | Windows PowerShell 5.1（观察者 `window-info.ps1` 使用） |
| 系统命令 | `icacls.exe`、`taskkill.exe`、`schtasks.exe`、`explorer.exe`、`cmd.exe` |
| Node.js | 24.15.0 —— 已随包放在 `node\node.exe`，无需另装 |
| Electron | 43.3.0 —— 已随包放在 `electron\`，无需另装 |
| 插件 | dsh-pet 0.4.9 —— 已随包，NPM 依赖在 `plugin\node_modules\` |
| ffmpeg | **仅制作角色素材时需要**（运行不需要） |

详见 `docs\外部依赖清单.md`。

## 快速开始

1. 将压缩包解压到任意**可写**目录（推荐 `E:\DSH桌宠`；不要放在 `C:\Program Files` 等需要管理员权限的位置，因为要写配置、收紧 AI 密钥文件权限、注册开机自启）。路径可包含中文。
2. 双击 `dsh-pet.exe`。若之前没有运行，控制台会自动启动桌宠；关闭主窗口默认最小化到托盘。
3. 托盘只保留控制台这一个图标（`main-config.jsonc` 中 `trayEnabled: false`）。双击托盘图标打开主界面；右键菜单：
   - **显示主界面**
   - **切换形象**（每个角色一个勾选项，当前桌面显示的被勾选；点击即切换）
   - **打开 AI 设置**
   - **让她说一句**
   - **启动全部 / 停止全部 / 退出**
4. **填 AI 设置**：点主界面「AI 设置」或托盘「打开 AI 设置」，在打开的窗口中填写 API（如 DeepSeek 的 baseUrl、model、apiKey 等）并保存。API Key 只保存在本机 `dsh-pet-standalone-home\dsh-pet\standalone-ai.json`，该文件不入库。
5. **切换形象**：在控制台「控制」区的「切换形象」下拉框选择角色，点「切换」；选中的角色显示在桌面（`display: both`），其余隐藏（`display: none`）。
6. **导入新形象**：把形象包 zip 拖进控制台窗口，或点「导入形象包…」。校验通过后会备份旧文件、解压到 `dsh-pet-standalone-home\dsh-pet\pet\<角色名>\`，并自动切换到新角色。

首次启动会在 Windows 计划任务中注册「DSH桌宠桌面中心」（控制台勾选「开机自启」时）；取消勾选或执行 `dsh-pet.exe --task off` 可移除。

## 命令行

```
dsh-pet.exe                      打开控制台
dsh-pet.exe --start --tray       后台启动并隐藏到托盘
dsh-pet.exe --stop               停止桌宠与观察者
dsh-pet.exe --say 你好           让当前桌宠说一句
dsh-pet.exe --open-settings      打开 AI 设置窗口
dsh-pet.exe --status status.json 把运行状态写到 JSON 文件
dsh-pet.exe --list-pets          列出所有角色（id、显示状态、来源、名字）
dsh-pet.exe --switch-pet 莉莉    切换桌面显示到指定角色
dsh-pet.exe --install-pack 包.zip 导入形象包
dsh-pet.exe --task on|off        注册/移除开机自启计划任务
dsh-pet.exe --autostart on|off   注册/移除启动文件夹快捷方式（备用）
```

> 带空格或中文的路径请加引号，例如 `"E:\DSH桌宠\dsh-pet.exe" --switch-pet 莉莉`。若从受限终端调用，请确保终端处于正常的用户权限（控制台启动的 Node/Electron 需要有权限修改自身配置文件 ACL）。

## 角色与形象包

### 角色目录（推荐布局）

每个角色独立一个文件夹：

```
dsh-pet-standalone-home\dsh-pet\pet\莉莉\
├─ 莉莉-config.jsonc          # 必须；pets[0].id 必须与文件夹名一致
├─ 莉莉-animation\            # 必须；webm 直接放在这里，不要再套 webm 子目录
│  ├─ 待机呼吸.webm
│  ├─ 东张西望.webm
│  └─ ...
├─ 莉莉-memes\                # 可选；配图 PNG，文件名与 config 的 memes 键一致
│  ├─ 百合花问候.png
│  └─ ...
├─ 莉莉-avatar.png            # 可选；头像
└─ 莉莉-character.png         # 可选；立绘
```

**动画 WebM 规格**：640×360、24 fps、VP9 + Alpha（`alpha_mode=1`）、4.9–10 秒、角色正面朝向、完整在画面内并留边（详见 `docs\角色形象制作提示词.md`）。

**配图隔离规则**：角色的配图只从自己的 `pet\<角色名>\<角色名>-memes\` 读取；没有自己的配图目录/配图就不生成配图，**不会**回退借用其他角色或内置蓝毛女仆的配图。`莉莉-config.jsonc` 的 `memes` 里每个条目需要同名 `.png` 才会进入配图池。

### 形象包 zip 结构

```
pet/
└─ 莉莉/
   ├─ 莉莉-config.jsonc
   ├─ 莉莉-animation/
   │  ├─ 待机呼吸.webm
   │  └─ ...
   ├─ 莉莉-memes/            # 可选
   └─ 莉莉-avatar.png        # 可选
```

- 压缩包必须包含 `pet/` 目录，条目上限 2000、总大小上限 512 MB、单条目上限 200 MB。
- 兼容旧的平铺包：`pet\莉莉-config.jsonc` + `pet\莉莉-animation\*.webm`（或旧式 `pet\莉莉-animation\webm\*.webm`）；导入器会自动整理进 `pet\莉莉\`。**新包请直接用上面的文件夹结构。**
- 校验内容：JSONC 可解析；`animations` 存在且引用的动画名都有对应 `.webm`；`pets` 非空、`id` 合法（≤64 字符、不含 `\ / :` 和控制字符）、`size > 0`。缺少动画时会列出缺失的动画名。
- 同名角色的旧文件会先备份到 `dsh-pet-standalone-home\dsh-pet\pet-backups\<yyyyMMdd-HHmmss>\`。

### 核心配置字段

`<角色名>-config.jsonc`（节选）：

```jsonc
{
  "pets": [
    {
      "id": "莉莉",
      "name": "莉莉",
      "size": 462,
      "display": "both",          // web | desktop | both | none
      "balanceEnabled": false,
      "whisperEnabled": true,
      "workStatusEnabled": false,
      "position": { "corner": "top-right", "marginX": 24, "marginY": 100 }
    }
  ],
  "animations": {
    "idle": ["待机呼吸"],
    "turn": ["东张西望"],          // 必须播放完会自然转身朝向的动画
    "drag": ["被拖拽悬空"],        // 被鼠标拎起的悬空姿势
    "clicks": ["温柔浅笑", "闭眼倾听", "心疼关切", "迷糊困惑", "得意漂移"],
    "moves": {
      "default": { "minDist": 60, "maxDist": 240, "margin": 20, "leadSec": 2, "tailSec": 2 },
      "actions": [{ "name": "走路" }]
    },
    "categories": [
      { "id": "小动作", "weight": 80, "actions": ["专注调香", "怀念微怅", "白猫蹭腿", "坐姿翻日记"] }
    ],
    "events": {
      "balance": ["温柔浅笑", "闭眼倾听", "专注调香", "怀念微怅", "心疼关切", "迷糊困惑"],
      "whisper": ["碎碎念-细语", "碎碎念-追忆", "碎碎念-迷糊"]
    }
  },
  "memes": {
    "晚安": "抱白猫打盹冒睡泡，适合晚安、困了、结束对话"
  }
}
```

`main-config.jsonc` 中的常见全局字段：`trayEnabled`（`false` 关闭插件自带托盘，只保留控制台托盘）、`whisperImageEnabled`、`chatImageEnabled`、`physics`、`font`、`animationWeights`、`chatMemoryRounds`、`chatImageLimit` 等。`display` 写在每个角色的 `pets[]` 里；`display` 为 `desktop`/`both` 的才会生成桌面小窗。

## 配置与日志

| 文件 | 说明 |
|---|---|
| `dsh-pet-standalone-home\dsh-pet\main-config.jsonc` | 全局设置（托盘开关、物理、字体、图片开关等） |
| `dsh-pet-standalone-home\dsh-pet\pet\<角色>\<角色>-config.jsonc` | 单个角色配置（显示位置、动画池、配图定义等） |
| `dsh-pet-standalone-home\dsh-pet\standalone-ai.json` | AI 设置与 API Key；**首次在 AI 设置窗口保存后生成，不要提交到 Git** |
| `pet-watch\config.json` | 观察者配置（`petId` 默认 `莉莉`、轮询间隔、软件分类、敏感词等；`api.apiKey` 留空时使用 AI 设置里的 Key） |
| `dsh-pet-standalone-home\dsh-pet\logs.txt` | 插件运行日志（报错、动画加载失败、碎碎念生成等） |
| `pet-center\trace.log` | 控制台调试跟踪日志 |
| `pet-watch\watch.log` | 观察者日志 |

运行期只读写本目录（以及本目录下的 `winenv\` 环境变量重定向目录）；不会再读 DSH 的 `harness` 目录或 `%APPDATA%` 里的旧文件。

## 常见问题（FAQ）

**Q：桌宠只剩白色名字气泡，看不到角色？**
写入的动画路径/文件名与 `配置` 不匹配，或视频加载失败。打开 `logs.txt` 搜索 `素材加载失败` / `video error`。
最常见原因：把 webm 放进了 `莉莉-animation\webm\` 子目录。本框架要求直接放 `pet\莉莉\莉莉-animation\<动画名>.webm`。修好后在控制台点「重启桌宠」或在托盘切换一次形象。

**Q：播放 `被拖拽悬空` 等动作时，画面顶部/边缘像被切平了？**
这不是引擎的遮挡：桌面小窗的 16:9 舞台与视频画幅一致，画面完全显示；如果素材人物本身超出了 640×360 画面或贴到画框边缘，会呈现「平切」。请让 AI 重出该段，把角色完整放在画面中央安全区并留边（详见 `docs\角色形象制作提示词.md`）。与点击/拖拽交互区域（固定热区）不同，这只是素材画幅问题。

**Q：提示 `Cannot securely load standalone AI settings.`**
`standalone-ai.json` 的权限不符合插件要求（例如被继承的 `Authenticated Users`/`Users` ACE，或在低完整性 shell 中运行）。在**普通权限**的命令行执行（把路径换成你的实际目录）：
```cmd
icacls "E:\DSH桌宠\dsh-pet-standalone-home\dsh-pet\standalone-ai.json" /inheritance:r /grant:r "%USERDOMAIN%\%USERNAME%:F"
```
然后重启桌宠。若文件不存在，直接打开 AI 设置保存即可自动创建。

**Q：拖入形象包报「缺少动画文件（pet\莉莉-animation\）：…」**
检查 webm 是否都在 `pet\莉莉\莉莉-animation\` 顶层；不要在中间多套一层 `webm`。如果包结构正确却报错，可能是旧控制台实例仍在运行：右键托盘「退出」，再重新打开 `dsh-pet.exe` 后重拖入。

**Q：托盘出现了两个图标？**
AI 设置里把「系统托盘」开关打开了，会重新启用插件自带托盘。关闭该开关（`main-config.jsonc` 的 `trayEnabled: false`）后重启桌宠，即只保留控制台托盘。

**Q：和 DSH 内置桌宠插件同时运行？**
本独立版与 DSH 自带的桌宠插件各自使用独立数据目录，互不共享文件。两者同时开启桌面显示会在同一位置重叠，请只保留一个；若要在 DSH 插件里使用角色形象，把 `pet\<角色名>` 复制到 DSH 数据目录（`%DSH_HOME%\dsh-pet\pet\`）并在 DSH 侧配置，不要开独立版。

**Q：在沙箱/受限终端里启动失败？**
插件启动时会用 `icacls` 收紧 AI 设置文件权限；低完整性/沙箱终端可能无权修改 ACL。请从资源管理器正常双击 `dsh-pet.exe` 运行。

**Q：移动了文件夹后开机自启失效？**
开机自启计划任务指向原路径，移动后需重新勾选「开机自启」或执行 `dsh-pet.exe --task on`。

**Q：怎么卸载？**
托盘菜单「退出」→ 执行 `dsh-pet.exe --task off` 移除计划任务（若注册过）→ 删除整个目录即可。所有数据都在本目录内。

## 修改与重新编译

- 控制台源码：`source\console\PetCenter.cs`、`source\console\PetPackInstaller.cs`，编译命令见 `source\console\BUILD.md`。
- 插件源码：`plugin\dsh-pet\src\`（上游 dsh-pet 0.4.9 源码）；`plugin\dsh-pet\lib\` 是已打本地补丁的构建产物（角色独立文件夹 `petPackDirs`、配图按角色隔离 `memeDirsFor`、音频 `--disable-features=AudioServiceOutOfProcess`、Electron helper 的 user-data-dir 本地化、`DSH_PET_SETTINGS_LAUNCHER` 环境变量等）。直接更新 `lib` 时注意保留这些补丁。
- 观察者：`pet-watch\pet-watch.mjs`；AI 设置窗口：`pet-settings\main.js`。
- 自己制作新动画/配图：参考 `docs\` 下的提示词与规格文档。

## 上传 GitHub 的说明

- **推荐**：把本目录打成一个 zip，在 GitHub 仓库页面 **Releases → Draft a new release**，将 zip 作为 Release 附件上传（GitHub Release 单文件上限 2GB）。然后把 `source\`、`docs\` 和本 README 提交进仓库即可。
- **不要**直接把解压后的目录整个 `git add` + `git push`：`electron\electron.exe` 是 215 MB，超过 GitHub 普通仓库单文件 100 MB 的硬限制（`node\node.exe` 也有 87 MB），推送会被拒。若确实要把二进制纳入仓库，请使用 Git LFS 跟踪 `electron/`、`node/`、`plugin/`，或者只提交源码与文档，运行时文件放 Releases 附件。
- 上传前确认已排除个人数据：`.gitignore` 已忽略日志、缓存、`electron-profile/`、`pet-backups/`、`standalone-runtime.json`（含本机 token）、`standalone-ai.json`（含 API Key）、观察者状态与日志等。**不要提交 `standalone-ai.json` 或填了 API Key 的 `pet-watch\config.json`。**
- 随包的 `plugin\dsh-pet` 属于 dsh-pet 插件，其 `LICENSE` 在 `plugin\dsh-pet\LICENSE`；发布前请确认上游许可证允许再分发，并为你的仓库自行添加 LICENSE。
- 本包内置角色「莉莉」为示例素材（`dsh-pet-standalone-home\dsh-pet\pet\莉莉\`），如不希望公开可自行删除该文件夹并保留内置的蓝毛小女仆素材。

## 致谢

- 桌宠引擎与插件：[dsh-pet](https://www.npmjs.com/package/dsh-pet) 0.4.9
- 运行时：[Node.js](https://nodejs.org/) 24.15.0、[Electron](https://www.electronjs.org/) 43.3.0

## 来源与许可

本框架基于开源项目 [dsh-pet](https://github.com/PC2005-cloud/dsh-pet)（作者 PC2005-cloud）0.4.9 改造而来：把原本依附于 DSH 环境的桌宠，改造成可在 Windows 桌面全局独立运行的版本（自带 Node、Electron 与插件依赖，解压双击 `dsh-pet.exe` 即可使用）。按 dsh-pet 的二创约定，在此附上原作者 GitHub 地址：<https://github.com/PC2005-cloud/dsh-pet>

- 代码：MIT，见 [LICENSE](LICENSE)；随包的 `plugin/dsh-pet` 保留其上游 LICENSE。
- 内置角色素材（莉莉、蓝毛小女仆等动画与配图）：非官方同人素材，以 CC BY-NC-SA 4.0 发布（署名、非商业、相同方式共享）；角色形象权利归其权利人所有。详见 [NOTICE.md](NOTICE.md)。
- 莉莉桌宠素材包单独发布：<https://github.com/114514code/lili-desktop-pet>
- 仓库不含 Electron / Node 运行时与 `node_modules`（见 `.gitignore`）；开箱即用的完整包请从 Releases 下载。
