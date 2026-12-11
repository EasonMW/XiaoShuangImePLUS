# 小双输入法 PLUS — Windows 系统级 TSF 架构与特殊符号拼音直出设计方案

<!-- [Gemini] 新增 Windows TSF 长期系统级输入法设计（彻底解决光标跟随与文字遮挡）及拼音直出特殊符号设计规范。 -->

> **文档归属**：`[Gemini]` 产品方向、交互规范与验收标准  
> **协作交接**：交由 `[GPT]` 实现「特殊符号拼音直出」（随 v3.0 交付）并评估/推进 Windows TSF 分阶段落地。

---

## 一、特殊符号拼音直出（高优先级，随 v3.0 交付）

### 1. 产品体验规范
- **自然触发**：用户输入对应中文名称的拼音（支持全拼、双拼及合理前缀，如 `oumu`、`sheshidu`、`duihao`、`pai`、`jiantou`）时，在候选栏自动召回对应的特殊符号。
- **绝不喧宾夺主（排序铁律）**：
  - 正常汉字/词组永远优先排在第 1 位（例如输入 `oumu`：`1. 欧姆`、`2. Ω`；输入 `du`：`1. 度` / `2. 都` ... 后面柔和展示 `°` / `℃`）；
  - 符号候选位于第 2～5 位之间，不占用过多首页位置（同一次查询最多注入 **2 个**最相关符号，其余翻页可见）；
  - 符号候选不参与整句沉淀和错误词提权，避免污染个人词库，但可正常统计打字次数。
- **双拼全兼容**：符号表以标准全拼键（如 `ou mu`、`she shi du`）注册到独立符号查找表，自动兼容小鹤、微软、自然码等全部双拼切分结果，无需按双拼方案重复维护。
- **设置开关**：在 `AppConfig` 中新增 `SymbolCandidatesEnabled`（默认 `true`），可在设置页「智能习惯」或「输入方案」中随时开关。

### 2. 首批内置高频符号映射表（精选 ~120 项，零外部依赖）

| 分类 | 拼音示例 | 推荐符号 |
| :--- | :--- | :--- |
| **物理与工程单位** | `ou mu` / `she shi du` / `hua shi du` / `du` / `wei` / `zheng fu` / `qian fen hao` / `ping fang mi` / `li fang mi` | `Ω` `℃` `℉` `°` `μ` `±` `‰` `㎡` `m³` |
| **数学与逻辑** | `pai` / `wu qiong` / `wu xian` / `yue deng yu` / `bu deng yu` / `xiao yu deng yu` / `da yu deng yu` / `cheng hao` / `chu hao` / `gen hao` / `ping fang` / `li fang` / `qiu he` | `π` `∞` `≈` `≠` `≤` `≥` `×` `÷` `√` `²` `³` `∑` |
| **希腊字母** | `a er fa` / `bei ta` / `jia ma` / `de er ta` / `la mu da` / `xi ta` / `xi ge ma` / `fei` | `α` `β` `γ` `δ`/`Δ` `λ` `θ` `σ` `φ` |
| **箭头与方向** | `jian tou` / `you jian tou` / `zuo jian tou` / `shang jian tou` / `xia jian tou` / `shuang xiang jian tou` | `→` `←` `↑` `↓` `↔` |
| **勾选与常用标记** | `dui hao` / `da gou` / `cuo hao` / `da cha` / `xing xing` / `wu jiao xing` / `ai xin` / `yuan dian` / `zhu yi` | `✓` `✔` `✗` `✘` `★` `☆` `❤` `●` `○` `※` |
| **货币与商用符号** | `ren min bi` / `mei yuan` / `ou yuan` / `ying bang` / `ban quan` / `zhu ce shang biao` / `shang biao` | `¥` `$` `€` `£` `©` `®` `™` |
| **圈数字序号** | `quan yi` ～ `quan shi` | `①` `②` `③` `④` `⑤` `⑥` `⑦` `⑧` `⑨` `⑩` |

### 3. 验收标准（特殊符号）
1. 全拼 `oumu` 与小鹤双拼 `zmu`（`ou=z, mu=mu`）首页候选均出现 `Ω`，且 `欧姆` 保持第 1 位；
2. 全拼 `sheshidu` 首页出现 `℃`，`duihao` 首页出现 `✓`，`pai` 首页出现 `π`，`jiantou` 首页出现 `→`；
3. 选中上屏 `Ω` 后正常输出字符，且不会触发错误整句沉淀；关闭开关后不再出现符号候选。

---

## 二、Windows 系统级 TSF (`ITfTextInputProcessorEx`) 长期架构设计

### 1. 目标体验（对齐微软拼音 / 微信输入法）
- **100% 精准光标跟随，绝不遮挡文字**：通过 TSF `ITfContextView::GetTextExt(...)` 获取当前插入点/组合串的精确屏幕像素矩形 `(left, top, right, bottom)`：
  - 默认紧贴文字下方 **`bottom + 6px`**；
  - 若下方超出当前显示器 `rcWork` 工作区（含高 DPI 任务栏），自动翻至文字上方 **`top - candHeight - 6px`**；
  - 随着用户继续打字、换行或窗口移动，候选窗平滑实时跟随，**永不覆盖当前编辑行**；
  - 鼠标点击候选窗 `◀/▶` 翻页时仍保持当前坐标稳定，绝不追鼠标跳动。
- **原生行内预编辑（Inline Composition）**：组合拼音直接显示在目标应用的输入框内（带细下划线），选词后平滑替换为最终汉字。
- **全场景原生兼容**：原生支持 Windows 语言栏切换（`Win + Space`）、UWP/现代应用（新版记事本、微信 PC、Chrome/Edge、VS Code、Office）、管理员窗口以及游戏全屏/无边框窗口，不再受 `WH_KEYBOARD_LL` 全局低级钩子限制。

### 2. 推荐分层架构（供 `[GPT]` 评估技术选型）

```mermaid
flowchart LR
    App["目标应用\n(微信 / Chrome / VS Code / UWP)"]
    TSF["XiaoShuangTsf.dll (COM In-Proc)\nITfTextInputProcessorEx\nITfKeyEventSink\nITfContextView::GetTextExt"]
    IPC["低延迟本地 IPC\n(Named Pipe / Shared Memory)"]
    Host["XiaoShuangIme.exe (独立 UI & 引擎守护进程)\nImeEngine (百万词库 + 万象.gram + 智能习惯)\nCandidateRenderer / KeyboardHUD / SettingsWindow"]

    App <-->|"Windows TSF 原生接口"| TSF
    TSF <-->|"按键事件 / Preedit / Commit / CaretRect"| IPC
    IPC <--> Host
```

- **为什么推荐「极薄 TSF COM DLL + 独立 UI/引擎进程」架构**（微信输入法、小狼毫 Weasel 均采用此模式）：
  1. **沙箱与 UWP 兼容**：UWP/AppContainer 进程禁止加载大型运行时或直接访问用户目录写 `user_dict.json`，进程外守护进程可绕开沙箱限制，所有应用共享同一份 `mmap` 词库与个人学习状态；
  2. **极致内存与稳定性**：多个应用进程中仅注入几十 KB 的极薄 COM DLL，不重复加载词库；即使某个应用崩溃也不会拖垮输入法核心与设置中心；
  3. **100% 复用现有 UI**：现有的 GDI+ 主题化候选窗、键盘 HUD、设置中心、自动更新与智能习惯引擎全部零重写复用！

### 3. Phase 1 交互与状态细则（`[Gemini]` 确认补齐）

<!-- [Gemini] 回复 GPT 技术评估，明确行内预编辑样式、切焦/Esc/无布局行为及语言栏/托盘/掉线态显示规范。 -->

1. **行内预编辑（Inline Composition）规范**：
   - **视觉样式**：使用 TSF 系统显示属性细下划线（实线/点线），**行内显示带撇号分隔的拼写串**（如 `qing'cang'tian`），与候选窗顶部保持一致。
   - **结束与清理规则**：
     - 按 `Esc`：立即清空行内组合串并隐藏候选窗，吞掉该 `Esc` 不透传给宿主应用；
     - 跨应用/跨控件切焦：自动清空未提交的组合串并丢弃旧上下文回包，避免意外插入半截拼音；
     - 密码框/安全输入上下文：从最小闭环起直接直通放行，不进入 IPC 也不记录任何学习数据。
   - **临时无布局（`TS_E_NOLAYOUT` / 无效矩形）**：保留行内组合串并继续支持空格/数字键选词上屏，暂隐外置候选窗不乱跳，待下一次 `ITfTextLayoutSink` 返回有效布局矩形后立即恢复显示。
2. **语言栏、托盘图标与异常态规范**：
   - **候选窗隐藏时**：TSF 语言栏输入模式图标与本应用托盘图标 100% 同步（中文 `中` / 英文 `英`）；
   - **切出小双输入法（`Win+Space` 切至其他 IME）**：自动隐藏键盘 HUD 与候选窗，托盘图标切换为中性灰 `双`（不误导当前为中文态）；
   - **宿主进程掉线 / IPC 超时**：TSF DLL 立即清空残留组合串并放行后续按键直通（绝不卡死打字），后台静默尝试重连宿主。
3. **安装模式策略（用户已拍板确认）**：保留现有免提权普通钩子模式作为兜底，正式 TSF 组件采用一次性管理员安装至 `Program Files` 完成 x64/x86 COM 与 `ITfInputProcessorProfileMgr` 注册；开发阶段先用本地测试构建完成 Phase 1 验证。

### 4. 分阶段实施路线与验收里程碑

| 阶段 | 核心交付 | 验收条件 (`[Gemini]` 验收基准) |
| :--- | :--- | :--- |
| **TSF Phase 1：最小闭环** | 极薄 TSF COM DLL（`x64`，必要时补 `x86`）注册至 Windows 语言栏 + IPC 协议 + 接收按键与 `GetTextExt` 光标矩形 + 驱动现有候选窗精准跟随 | 在新版记事本、Chrome、VS Code、微信 PC 中通过 `Win+Space` 切出小双输入法 PLUS；打字与换行时候选窗严格紧贴光标下方/上方，**零遮挡文字** |
| **TSF Phase 2：全功能与状态同步** | 行内预编辑下划线、中英切换（左 Shift / 语言栏同步）、标点/简繁/全半角、密码框自动直通不拦截、智能习惯/符号全量接入 | 密码框自动直通不拦截且不学习；左 Shift 与系统语言栏状态 100% 同步；连续打字无卡顿、切换应用无残留组合串 |
| **TSF Phase 3：安装升级与平滑迁移** | Inno Setup 自动注册/卸载 TSF COM（免手动命令行），保留“旧钩子兼容模式”降级开关或平滑切换 | 全新安装与覆盖升级后开箱即用，卸载干净无残留语言栏项 |
