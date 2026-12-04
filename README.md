<div align="center">

# Antigravity Suite

**Antigravity 桌面端三合一整合启动器：汉化 + 免 TUN 透明代理 + Obsidian Prism 光学美化**

[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4?logo=windows)](https://github.com/yunxilove/antigravity-suite/releases)
[![Release](https://img.shields.io/github/v/release/yunxilove/antigravity-suite?label=release)](https://github.com/yunxilove/antigravity-suite/releases)
[![License](https://img.shields.io/github/license/yunxilove/antigravity-suite?color=blue)](LICENSE)
[![Downloads](https://img.shields.io/github/downloads/yunxilove/antigravity-suite/total)](https://github.com/yunxilove/antigravity-suite/releases)

> **English summary:** An all-in-one Windows launcher for the **Antigravity desktop IDE**, bundling Chinese localization, a transparent proxy that needs no TUN mode, and the Obsidian Prism optical UI. Shipped as a self-contained release — no .NET or Node.js required. **Desktop IDE only; the `agy` CLI is not supported.** Licensed under GPL-3.0. See [Credits & License](#致谢与开源协议credits--license).

</div>

---

## 视觉预览

<div align="center">

<img src="docs/assets/icon.png" width="96" height="96" alt="Antigravity Suite 图标" />

**Antigravity Suite · 猫娘图标**

<br />

<img src="docs/assets/mascot-preview.png" width="520" alt="Gemini-chan 举牌状态卡预览" />

*Gemini-chan 举牌进度卡：汉化、代理注入与 Prism 挂载状态一目了然，全程无黑色终端窗口。*

</div>

---

> [!IMPORTANT]
> **本工具仅适用于 Antigravity 桌面端（IDE），不支持 `agy` CLI。**
> Antigravity Suite 围绕桌面客户端的安装目录、资源包与 `version.dll` 注入机制工作，CLI 版本没有这些结构，因此不在支持范围内。请勿将本工具用于 CLI 环境。

> [!NOTE]
> 本项目与 Google LLC 无任何隶属或授权关系。使用本工具即表示你已知晓：第三方注入与汉化可能随官方客户端更新而失效，请以 Release 页面的最新版本说明为准。

## 目录

- [视觉预览](#视觉预览)
- [为什么是「三合一」](#为什么是三合一)
- [功能亮点](#功能亮点)
- [下载与安装](#下载与安装)
- [双快捷方式设计（v1.0.1）](#双快捷方式设计v101)
- [命令行参数](#命令行参数)
- [代理端口配置](#代理端口配置)
- [卸载与还原](#卸载与还原)
- [常见问题](#常见问题)
- [致谢与开源协议](#致谢与开源协议credits--license)

## 为什么是「三合一」

Antigravity 桌面端生态里有三件被反复需要的「增强」：中文界面、稳定的网络访问、更好看的 UI。它们分别由三个独立的上游项目提供，但安装、配置、以及与客户端更新的兼容问题往往相互纠缠。

**Antigravity Suite 把它们收束成一套工具：** 日常由官方 `Antigravity` 快捷方式直连客户端，零额外开销；需要修复时再点「Antigravity Suite」猫娘快捷方式，自动完成汉化、代理注入、光学 UI 挂载与官方快捷方式修复——不需要你手动搬运 DLL、打补丁或维护 Node 环境。

## 功能亮点

### 1. 开箱即用的独立发行版

Release 包内置自包含启动器与精简版 `node.exe`，**无需预装 .NET 运行时或 Node.js**。下载、解压、双击即可运行，对系统零额外依赖。

### 2. C 盘集中收纳与双快捷方式

所有组件、备份与缓存统一收拢在默认目录 `C:\AntigravitySuite\` 下。桌面保留两个职责清晰的快捷方式：

| 快捷方式 | 图标 | 职责 |
| --- | --- | --- |
| **Antigravity** | 官方图标 | 日常启动，直接运行 `Antigravity.exe --remote-debugging-port=0`，不经过启动器 |
| **Antigravity Suite** | 猫娘图标 | 按需修复：汉化、代理注入、Prism 挂载、修复官方快捷方式，并自动打开客户端 |

不污染用户目录，不散落临时文件，卸载时便于整体清理。详见 [双快捷方式设计（v1.0.1）](#双快捷方式设计v101)。

### 3. 首次引导配置代理端口

首次启动会引导你填写本地代理端口，并**自动探测系统代理设置**作为默认值。内置常见客户端端口对照，填错也会给出明确提示：

| 客户端 | 常见本地端口 | 说明 |
| --- | --- | --- |
| Clash for Windows | `7890` | Mixed 混合端口（HTTP/SOCKS） |
| Clash Verge / Verge Rev | `7897` | 默认 Mixed 端口，可在设置中修改 |
| v2rayN | `10808` / `10809` | `10808` 为 SOCKS，`10809` 为 HTTP |
| Mihomo (Clash Meta) | `7890` | 默认 Mixed 端口 |

> 端口以你实际客户端的「混合端口 / HTTP 端口」为准。本工具采用**进程级透明代理**方案，无需开启 TUN 模式，也不修改系统全局代理。

### 4. 零开销日常启动与按需自愈

- **日常零开销：** 双击官方 `Antigravity` 快捷方式即直接启动客户端（带 `--remote-debugging-port=0`），**不经过启动器**，没有额外进程与等待。
- **按需自愈：** 客户端自动更新会覆盖安装目录、移除注入文件。此时点一次 `Antigravity Suite`，启动器会幂等比对汉化标记与代理注入哈希，只补齐缺失部分，然后自动打开客户端——无需手动重装。
- 备份文件保存在套件目录内，任何写入前均先做快照，便于回滚。

### 5. 光学 UI 挂载与配置保护

- 官方快捷方式固定携带 `--remote-debugging-port=0`，保证 Obsidian Prism 光学 UI 能够成功挂载（端口由系统分配，避免冲突）；启动器修复时会自动校正该参数。
- **严格保护用户配置与壁纸：** 注入过程不覆盖你的设置、主题、壁纸、`asar-cache.txt` 与代理 `config.json`；升级或还原时按快照精确恢复。

## 下载与安装

1. 前往 [Releases](https://github.com/yunxilove/antigravity-suite/releases) 下载最新 `AntigravitySuite-*.zip`。
2. **方式 A（推荐）**：解压后双击 `AntigravityLauncher.exe`，按引导完成首次配置。
3. **方式 B（静默安装）**：解压后在该目录打开终端，执行：

   ```bat
   AntigravityLauncher.exe --install
   ```

   启动器会将运行文件收纳至 `C:\AntigravitySuite\`，并在桌面创建 **Antigravity**（官方）与 **Antigravity Suite**（猫娘）两个快捷方式。

4. **日常使用：** 双击桌面上的 **Antigravity** 快捷方式直接启动客户端。
5. **需要修复时**（首次安装、客户端自动更新后汉化/代理失效）：双击 **Antigravity Suite** 猫娘快捷方式，等待举牌进度卡完成并自动打开客户端即可。

> 若系统提示 SmartScreen，请核对下载来源为本仓库 Release，再选择「更多信息 → 仍要运行」。

## 命令行参数

| 参数 | 作用 |
| --- | --- |
| *(无参数)* / 双击 **Antigravity Suite** | 修复并启动：检测 → 补齐汉化/代理/Prism → 修复官方快捷方式 → 打开客户端 |
| `--patch-only` | **只修复不启动**：执行汉化、代理注入、Prism 挂载与官方快捷方式修复，完成后退出 |
| `--install` | 安装/初始化：收纳文件到 `C:\AntigravitySuite\`，创建两个桌面快捷方式，引导配置 |
| `--config` | 重新打开配置向导（修改代理端口等） |
| `--status` | 查看当前状态：汉化标记、代理注入哈希、备份与客户端版本 |
| `--restore` | 还原原生客户端：移除汉化与代理注入，恢复注入前的备份快照 |
| `--uninstall` | 卸载：移除快捷方式与套件文件（保留的配置会明确提示） |

> 日常启动无需带任何参数——直接双击官方 **Antigravity** 快捷方式即可。

示例：

```bat
:: 只修复汉化 / 代理 / Prism，不启动客户端
AntigravityLauncher.exe --patch-only

:: 查看状态
AntigravityLauncher.exe --status

:: 更换代理端口
AntigravityLauncher.exe --config

:: 完全还原客户端并卸载
AntigravityLauncher.exe --restore
AntigravityLauncher.exe --uninstall
```

## 代理端口配置

- 首次运行向导会读取 Windows 系统代理设置，自动填入建议端口。
- 若未检测到系统代理，按上表选择你所用客户端的**混合端口**。
- 修改端口后无需重装，下次启动时注入哈希会自动更新并重新生效。
- 本方案不依赖 TUN 虚拟网卡，不改变系统全局代理设置，退出启动器后不影响其他程序。

## 双快捷方式设计（v1.0.1）

v1.0.1 起，安装器不再让日常启动绕经启动器，而是在桌面创建两个职责分离的快捷方式：

### 1. `Antigravity` —— 日常启动（官方快捷方式）

```text
双击桌面「Antigravity」
        └─▶ Antigravity.exe --remote-debugging-port=0
```

- 目标就是官方客户端本体，**不经过 AntigravityLauncher.exe**，没有额外的启动器进程与检测耗时。
- 携带 `--remote-debugging-port=0` 仅用于让 Obsidian Prism 光学 UI 挂载，端口由系统自动分配，不影响日常使用。
- 这是每天唯一需要点击的快捷方式。

### 2. `Antigravity Suite` —— 按需修复与注入（猫娘图标）

```text
双击桌面「Antigravity Suite」
        │
        ├─ 显示 Gemini-chan 举牌进度卡（无黑色终端窗口）
        ├─ 读取 config.json（首次则进入配置向导）
        ├─ 检测汉化标记 ──不一致──▶ 重新汉化
        ├─ 检测代理注入哈希 ──不一致──▶ 重新注入 version.dll
        ├─ 校验 Obsidian Prism 资源 ──缺失──▶ 重新挂载
        ├─ 修复官方「Antigravity」快捷方式（含调试端口参数）
        └─ 自动打开 Antigravity
```

**只在以下场景点击它：**

- 首次安装或重新安装之后；
- Antigravity 自动更新覆盖了汉化 / 代理注入文件；
- 官方 `Antigravity` 快捷方式被更新重置，光学 UI 或代理失效；
- 需要执行 `--patch-only` 做一次纯修复（不启动客户端）。

整个修复过程在猫娘举牌状态卡中展示进度：成功、失败与日志入口一目了然，不会弹出黑色命令行窗口。修复写入的状态可随时通过 `--status` 查看。

> 幂等设计：重复点击 `Antigravity Suite` 不会重复重打包——已同步的汉化标记、代理哈希与 Prism 资源会被直接跳过，因此修复通常只需数秒。

## 卸载与还原

| 目标 | 命令 |
| --- | --- |
| 仅还原客户端为原生状态 | `AntigravityLauncher.exe --restore` |
| 还原并移除套件与快捷方式 | `--restore` 后执行 `--uninstall` |

卸载不会删除你的 Antigravity 账号数据与编辑器配置；套件目录中的备份可在确认无误后手动删除。

## 常见问题

**Q：启动后界面仍是英文？**
双击 **Antigravity Suite**（或运行 `--patch-only`）重新执行汉化与注入，完成后会自动打开客户端；也可用 `--status` 查看汉化标记。若客户端刚更新，这一步会重新适配。仍无效请携带状态输出提交 Issue。

**Q：代理已开启但仍无法联网？**
确认填写的协议（推荐 `socks5`，混合端口 `7890`/`7897` 通常同时支持 `socks5` 与 `http`）与本地代理软件一致；可在 `--config` 中修改后重启。本工具不接管系统代理，请勿同时关闭本地代理客户端。

**Q：支持 macOS / Linux 吗？**
不支持。本项目面向 Windows 桌面端，注入机制依赖 `version.dll`。

**Q：支持 `agy` CLI 吗？**
不支持，见文首说明。

## 致谢与开源协议（Credits & License）

Antigravity Suite 站在三个优秀开源项目的肩膀上。没有它们，就没有这个整合启动器：

| 上游项目 | 作者 | 作用 | 协议 |
| --- | --- | --- | --- |
| [obsidian-prism](https://github.com/RMvdesi/obsidian-prism) | **[@RMvdesi](https://github.com/RMvdesi)** | Optical UI & Motion Suite for Antigravity Desktop | GPL-3.0 |
| [antigravity2-cn](https://github.com/qqxpee/antigravity2-cn) | **[@qqxpee](https://github.com/qqxpee)** | Antigravity 2.0 中文本地化引擎与注入器 | MIT |
| [antigravity-proxy](https://github.com/yuaotian/antigravity-proxy) | **[@yuaotian](https://github.com/yuaotian)** | Windows 透明 DLL 代理注入（`version.dll`、`antigravity-proxy.vsix`） | BSD-2-Clause / 开源 |

特别感谢 **RMvdesi**、**qqxpee**、**yuaotian** 三位作者的出色工作与开源精神。

发行包中若包含 Node.js 运行时（精简 `node.exe`），其版权归 Node.js contributors 所有，依 [MIT License](https://nodejs.org) 分发。完整第三方归属与许可文本见 [NOTICE](NOTICE)。

### 许可协议

本项目以 **GNU General Public License v3.0（GPL-3.0）** 发布。你可以自由使用、修改与再分发，但衍生作品须同样以 GPL-3.0 开源，并保留原始版权与归属声明。完整文本见 [LICENSE](LICENSE)。

```text
Copyright (C) 2026 yunxilove and contributors

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.
```

### 非隶属声明

本项目为社区独立项目，与 **Google LLC** 无任何隶属、授权或赞助关系；亦不代表上述上游项目作者的官方立场。「Antigravity」及相关标识归其各自权利人所有。

---

<div align="center">

如果这个项目帮到了你，欢迎点一个 ⭐ Star，或到 [Issues](https://github.com/yunxilove/antigravity-suite/issues) 反馈问题。

</div>
