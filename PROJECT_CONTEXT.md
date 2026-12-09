# 小双输入法 PLUS — 项目上下文与开发交接文档

> 本文档由上一阶段「小双输入法 v1.7.0」完整开发上下文总结生成，供在 `C:\Users\admin\Desktop\小双输入法PLUS` 中直接承接并开展 **PLUS（AI 小模型预测 + 语法模型增强 + 系统级输入法）** 开发。

---

## 1. 现有基础项目与仓库信息
- **现有源码目录**：`C:\Users\admin\Desktop\双拼学习`
- **GitHub 仓库**：`https://github.com/EasonMW/XiaoShuangIme`
- **最新已发布版本**：`v1.7.0`（已推送至 `main` 与 `v1.7.0` 标签，GitHub Actions 自动构建发布）
- **本机已就绪工具链**：
  - `.NET 10 SDK`（`10.0.401`，已验证 Native AOT 可用）
  - `Visual Studio 2022 BuildTools` / `Community`（含 MSVC 链接器）
  - `Inno Setup 7`（`C:\Program Files\Inno Setup 7\ISCC.exe`）
  - `Git`（已完成 GitHub 凭据授权，支持直接推送）

---

## 2. 现有架构与核心成果（v1.7.0）
项目采用**跨平台核心 + 原生平台前端**的分层架构，全部基于 **.NET 10 Native AOT**（无运行时依赖、零反射）：

```text
ShuangpinIme.slnx
├── src/ShuangpinIme.Core/          # 纯 C# 跨平台核心引擎 (net10.0, AllowUnsafeBlocks, AOT-safe)
│   ├── Models/ImeModels.cs         # 配置、候选词、视图状态、JSON 源生成上下文 (CoreJsonContext)
│   ├── Schemes/SchemeCatalog.cs    # 8 大主流双拼方案 + 五笔86字根口诀 + JSON 规则导入导出
│   ├── Pinyin/PinyinTable.cs       # 完整合法音节表 + 双拼/全拼/简拼/全简混拼切分器
│   ├── Lexicon/BinaryLexicon.cs    # 零 GC 堆 mmap 二进制词库 (XSLX v2)，O(log N) 指针二分查找
│   ├── Lexicon/LexiconStore.cs     # 雾凇拼音(8105+base) + 五笔86 + 搜狗 .scel + 用户自学习词库
│   ├── Lexicon/LexiconUpdater.cs   # 雾凇词库后台自动定期在线更新 (jsDelivr + GitHub 双源)
│   ├── Engine/ImeEngine.cs         # Top-K Beam Viterbi 整句解码 + 智能联想 + 自动造词 + 纠偏强化
│   ├── Text/TextTransform.cs       # 中文标点（含成对引号交替）、半角/全角、简繁转换钩子
│   ├── Stats/TypingStatsTracker.cs # 实时打字速度(CPM)、准确率、首选命中率、S+/S/A/B/C 综合评级
│   └── Updater/AppUpdater.cs       # GitHub Releases API 实时查更 + 多源加速直下 + PE 校验
├── src/ShuangpinIme.NativeLib/     # 跨平台 C-ABI 动态库 (.dll/.dylib/.so) + include/shuangpin_ime.h
├── src/ShuangpinIme.Windows/       # 纯 Win32 + GDI+ 桌面端 (无 WinForms/WPF)
│   ├── Native/Win32.cs & GdiPlus.cs# [LibraryImport] 绑定、SendInput Unicode、LCMapStringEx、注册表自启
│   ├── Rendering/                  # KeyboardRenderer (键盘HUD)、CandidateRenderer (含◀/▶点击翻页)、TrayIconGenerator (动态中/英图标)
│   └── App/                        # ImeHostApp (全局钩子/热键/更新)、SettingsWindow (ClearType 暗色独立设置中心 + 内置模态弹窗)
├── tests/ShuangpinIme.Core.Tests/  # 55 项核心自动化测试 (55/55 全通过)
├── installer/                      # XiaoShuangIme.iss + 内置 ChineseSimplified.isl (兼容 Inno Setup 6/7)
└── .github/workflows/release.yml   # GitHub Actions 云端自动测试 + Native AOT + Inno Setup 发版
```

### 已验证的关键性能与功能指标
- **极致性能**：全量 **684,050** 词条（54.8 万雾凇拼音 + 13.6 万五笔 86）通过 `dicts/lexicon.bin` 内存映射加载，启动仅 **5～8 ms**，常驻私有内存仅 **~6.3 MB**（工作集 ~17.8 MB）。
- **主打能力**：主打**小鹤双拼 & 小鹤音形**，同时内置微软、自然码、搜狗、智能ABC、紫光、拼音加加共 8 大双拼方案 + 只用全拼 + 五笔 86 + 五笔拼音混输。
- **智能解码**：双拼+全拼同时混输、简拼（`shm`→`什么`、`wmjttqbc`→`我们今天天气不错`）、全简混拼（`zmyang`→`怎么样`、`weishm`→`为什么`）、半输入前缀补全（`shenm`→`什么`）、单字母高频全音节召回（`l`→`来/里/老/啦/了`）、双拼奇数键补全、无空候选兜底。
- **日常体验**：中文/英文标点（`Ctrl+.`）、半全角（`Shift+Space`）、简繁实时转换（`Ctrl+Shift+F`，原生 `LCMapStringEx` 0 MB 开销）、仅打字弹出键盘提示、通知栏动态 `中/英` 图标、开机自启默认开启、打字速度与准确率评分系统、应用内一键静默直更。

---

## 3. 「小双输入法 PLUS」下一阶段开发目标（AI 与深度增强路线）

### 目标 A：离线中文 N-gram 语法模型（高性价比，保持超轻量）
- 接入开源中文语言模型（如 Rime 社区万象 `.gram` / KenLM 压缩 N-gram 模型，~30–50 MB，采用 `mmap` 零堆内存加载）。
- 将 2-gram / 3-gram 条件概率直接接入 `ImeEngine.DecodeViterbiTopK`，替代当前轻量种子 Bigram，将长句盲打与同音词准确率提升至 **95%+**，依然保持 < 1 ms 响应。

### 目标 B：内置本地 AI 小模型预测引擎（核心 PLUS 卖点）
- **核心理念**：不取代逐键拼音切分（保证 1 ms 跟手度），采用 **“传统引擎毫秒出字 + 本地小模型异步语境预测”** 分层架构。
- **底层集成**：直接打包轻量原生 `llama.cpp` 推理库（`llama.dll`，~5 MB，无需用户装 Ollama 或 Python）+ 4-bit 量化中文小模型（如 `Qwen2.5-0.5B-Instruct-Q4_K_M.gguf`，约 350 MB）。
- **安装包形态**：
  - 方案 1：主安装包精简（~15 MB），安装向导可选勾选或在设置中心「AI 预测」页**一键下载并启用本地小模型**；
  - 方案 2：同步提供 **All-in-One 完整离线安装包**（直接托管 GitHub Releases，单文件上限 2 GB）。
- **两大 AI 杀手级功能**：
  1. **语境语义重排（Context Rerank）**：维护最近 30～60 字的滑动上下文窗口，异步对 Top-K 整句候选按语义重排（解决专业术语与长距离语境同音词）。
  2. **Tab 幽灵字整句续写（Ghost Text Completion）**：打字停顿 ~250–350 ms 或上屏后，异步预测后续 5～15 字的续写内容展示在候选栏/幽灵条中，按 **`Tab`** 一键整句上屏。
- **内存治理**：支持 **空闲自动卸载模型**（例如 5 分钟未触发 AI 预测则自动释放模型权重，内存瞬间回落到 ~6–15 MB）。

### 目标 C：跨平台系统级 IME 落地（预留演进）
- 复用 `ShuangpinIme.NativeLib` 的 C-ABI 接口：
  - Windows：升级为系统级 **TSF (`ITfTextInputProcessorEx`) COM DLL**（解决部分 UWP/游戏/管理员窗口钩子限制，并获得原生精准光标跟随）。
  - macOS / Linux：分别对接 `InputMethodKit` 与 `Fcitx5`。

---

## 4. 开发中踩过的关键坑（避免重复踩雷）
1. **GDI+ 文字裁切与模糊**：
   - `UpdateLayeredWindow` 下 `AntiAliasGridFit` 偏糊且非 255 透明会透底；独立设置页必须用标准双缓冲 `WM_PAINT` + `TextRenderingHintClearTypeGridFit` + `DwmSetWindowAttribute` 圆角。
   - 候选词宽度必须用 `GdipMeasureString` 实测，不能粗略估算，否则多字词会被 `NoWrap` 裁切。
2. **候选窗坐标锁定**：关闭键盘 HUD 时，若目标应用无 Win32 光标而回退鼠标坐标，候选窗在本次输入期间必须锁定 `(_candX, _candY)`，否则点击 `◀/▶` 翻页会追着鼠标跑。
3. **单字母前缀扫描截断**：在混排多字词的有序索引中，单字母不能直接 `LookupPrefix("l", limit)`（会被几百个 `la ...` 多字词占满），必须遍历 `PinyinTable.ValidSyllables` 中匹配前缀的所有合法单音节逐一精确查询再全局按字频排序。
4. **GitHub Actions CI 兼容**：`windows-latest` 预装的是 Inno Setup 6（不含 `ChineseSimplified.isl`），必须随仓库保留 `installer/ChineseSimplified.isl`；在线检查更新应优先查 GitHub Releases API（避免 jsDelivr `@main` 缓存数小时延迟）。
5. **`.gitignore` 路径锚定**：忽略根目录旧原型文件时必须加前导斜杠（如 `/App/`、`/Program.cs`），避免误忽略 `src/` 下的同名目录或文件。

---

## 5. 新项目启动建议
1. 可直接从 `C:\Users\admin\Desktop\双拼学习` 复制 `src/`、`tests/`、`installer/`、`dicts/`、`schemes/`、`.github/`、`ShuangpinIme.slnx`、`version.json` 到本目录作为 `v2.0.0-plus` 起点。
2. 新会话开始时，直接让助手阅读本文件 `PROJECT_CONTEXT.md`，并指定先启动 **目标 A（离线 N-gram 语法模型）** 或 **目标 B（内置 `llama.cpp` + 0.5B 小模型 Tab 续写）** 即可无缝继续开发！
