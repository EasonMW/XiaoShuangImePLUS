# 小双输入法 PLUS — Android 移植、语音识别与性能功耗优化设计方案

<!-- [Gemini] 新增 Android 端产品方向、语音识别交互与性能/耗电/内存优化设计方案，供 GPT 评估技术约束并拆解实现。 -->

> **文档归属**：`[Gemini]` 产品方向与页面交互设计  
> **协作交接**：交由 `[GPT]` 评估 `ShuangpinIme.NativeLib` 的 `android-arm64` Native AOT / JNI 可行性，并推进分阶段实现与基准测试。

---

## 1. 产品定位与核心原则（为什么不能照搬 PC 端方案）

Android 系统级输入法（`InputMethodService`）与 Windows 桌面端存在本质差异：
1. **严格内存红线**：中低端 Android 机型对后台常驻 IME 内存非常敏感，PSS 超过 **120–150 MB** 极易被系统 `LMKD` 强杀，导致下次弹出键盘白屏或卡顿 1–2 秒。
2. **电池与发热敏感**：移动端不能常驻 450 MB 本地 LLM 或后台轮询；任何持续 CPU 满载都会触发温控降频。
3. **输入形态变化**：手机端小屏触控误触率高（需要**空间邻键容错**），且**语音输入**是移动端最高频、效率提升最直接的智能场景。

因此，Android 端确立 **「极速常驻核 + 离线流式语音 + 按需云/端 AI」** 三层分级架构：

```mermaid
flowchart TD
    UI["Android InputMethodService\n(原生 Canvas 键盘 + 语音交互层)"]
    
    subgraph L1["L1 常驻极速核 (< 25 MB PSS · < 1 ms · 0 后台耗电)"]
        Core["ShuangpinIme.NativeLib (android-arm64 .so)\n双拼/全拼/音形/五笔 + 空间容错"]
        Dict["mmap 只读词库 (lexicon.bin)\n0 MB JVM 堆"]
        Ngram["mmap 离线 N-gram (ngram.bin)\n2-gram/3-gram + 个人 3-gram 自学习"]
    end

    subgraph L2["L2 离线语音识别 (按需加载 · 闲置 45s 自动卸载)"]
        VAD["Silero VAD (~2 MB)\n静音检测自动停录"]
        ASR["sherpa-onnx 流式 ASR\nZipformer / Paraformer Int8 (~70-110 MB)\n或 SenseVoice-Small Int8 (~230 MB)"]
        Punc["轻量标点恢复 (ct-transformer Int8)\n自动补全逗号/句号/问号"]
    end

    subgraph L3["L3 可选高阶 AI (0 常驻内存)"]
        Cloud["云端极速 API (优先)\n口语顺句 / 润色 / 中英互译"]
        LocalLLM["本地 llama.cpp (仅 12GB+ 旗舰可选)\n断网兜底 · 用完 60s 卸载"]
    end

    UI --> L1
    UI --> L2
    UI --> L3
    Core --- Dict
    Core --- Ngram
    VAD --> ASR --> Punc
```

---

## 2. 跨平台内核复用策略（已与 `[GPT]` 对齐修订）

<!-- [Gemini] 按 GPT 可行性验证回执修订：Windows 无法跨平台编译 android-arm64 Native AOT，首版改为 .NET for Android 直接引用 ShuangpinIme.Core。 -->

- **Phase 1 确定路线（.NET for Android 直接引用 Core）**：由于 Windows 上 `NativeLib` 无法跨平台编译 `android-arm64`（且 Android Native AOT 仍属实验性），首版采用 **`.NET for Android` `InputMethodService` 直接项目引用 `ShuangpinIme.Core`**，零 JNI 胶水维护成本、零双端核心重写。后续若需进一步缩减 APK 体积，再对比 Linux/macOS CI 编译独立 `.so` + JNI。
- **预编译词库专用加载入口（必需）**：现有 `LexiconStore.LoadDirectory` 在目录仅有 `lexicon.bin` 时返回 0 条，需由 `[GPT]` 补充专用 `LoadBinaryCache(lexiconBinPath)` 入口，使 Android APK 仅需内嵌/释放预编译好的只读 `lexicon.bin` 与按需下载的 `.gram`。
- **需补齐的移动端能力**：在 Core 层补充 **26 键触控空间容错（Spatial Typo Tolerance）**（根据 QWERTY 邻键距离做低权重模糊纠偏，解决手机拇指按偏问题）。

---

## 3. 智能性保持方案（不依赖常驻大模型）

在手机端**默认不常驻本地 0.5B LLM**，通过三项组合保证比传统手机输入法更聪明：
1. **离线 3-gram N-gram + 个人 3-gram 习惯记忆**：`< 1 ms` 同步整句解码，零跳变、越打越懂个人口癖。
2. **快捷短语与剪贴板智能识别**：自动识别最近复制的验证码、地址、链接作为首条胶囊推荐，点击一键上屏。
3. **云端/离线双引擎 AI 助手（按需触发，绝不打扰打字）**：
   - 日常打字 0 弹窗、不劫持候选第 1 位；
   - 在语音说完后或工具栏点击「顺句 / 翻译 / 润色」时，优先走用户配置的 OpenAI 兼容快模型 API（0 内存、0 发热、高智商）；无网环境可选回退本地轻量模型。

---

## 4. 好用的语音识别方案与页面交互设计

### 4.1 语音引擎选型（全离线、支持中英混说、低延迟）
采用开源成熟方案 **`sherpa-onnx` (Android arm64 JNI)**，安装包本体保持 **< 20 MB**，语音模型包按需在设置页一键下载：

| 档位 | 推荐模型 | 下载体积 | 延迟与体验 | 适用人群 |
| :--- | :--- | :--- | :--- | :--- |
| **标准流式版（推荐）** | `Zipformer-bilingual-zh-en` (Int8) + `Silero VAD` + `ct-transformer` 标点 | ~95 MB | **边说边出字**（< 150 ms 延迟），中英混说极准，自动加标点 | 日常微信聊天、绝大多数手机 |
| **高精度全能版** | `SenseVoice-Small` (Int8) + `Silero VAD` | ~230 MB | 非流式但极快（10s 语音仅需 ~0.3s），自带标点，支持中/英/粤/日/韩 | 长段口述、方言/多语种用户 |
| **零下载兜底** | Android 系统 `SpeechRecognizer` / 云端 ASR API | 0 MB | 无需下载离线包，联网即用 | 极简尝鲜、低存储空间设备 |

### 4.2 页面与交互设计（核心体验）

```text
┌─────────────────────────────────────────────┐
│ [双]  今天天气不错   │  1.适合  2.去玩  [🎤] │  ← 顶部工具栏/候选条 (44dp)
├─────────────────────────────────────────────┤
│  Q   W   E   R   T   Y   U   I   O   P      │
│    A   S   D   F   G   H   J   K   L        │  ← 原生 Canvas 26 键
│  ⇧   Z   X   C   V   B   N   M   ⌫         │    (可选显示双拼键位提示)
│  123  中/英  [  长按说话 · 空格  ]  ，  发送 │  ← 长按空格直接触发语音！
└─────────────────────────────────────────────┘

【语音输入态（覆盖键盘区域，不跳离当前聊天框）】
┌─────────────────────────────────────────────┐
│  正在聆听... 帮我定明天下午三点的会议        │  ← 实时流式预览 + 自动标点
│             ▁▃▆█▆▃▁  (动态声波)              │
│   [ 取消 ]     [ 🎤 点按结束 ]    [ 顺句✨ ] │  ← 说完自动上屏，支持一键撤销/顺句
└─────────────────────────────────────────────┘
```

#### 核心交互规范（已补齐 `[GPT]` 审阅要求）

<!-- [Gemini] 补齐候选栏双状态、回车键动态语义、权限与下载流、会话隔离与撤销边界。 -->

1. **顶部栏双状态严格区分（44dp 固定高度，绝不抖动）**：
   - **状态 A · 拼写候选态（`HasActiveComposition == true`）**：左侧显示带隔音符的拼写预览（`preedit`），主区域横向可滑动展示候选词（第 1 项高亮），右侧为收起键盘/展开全屏候选按钮；此状态下隐藏工具栏图标避免误触。
   - **状态 B · 空闲工具栏 / 上屏联想态（`HasActiveComposition == false`）**：
     - 刚上屏且存在高置信联想词时，主区域展示 `1~5` 联想词胶囊（右侧保留独立 `[🎤]` 麦克风按钮）；任意输入新字母、按回车或句末标点立即清空联想退回工具栏。
     - 无联想词时展示简洁工具栏：`[双/设置]` `[剪贴板胶囊]` `[快捷短语]` `[主题]` `[🎤]`。
2. **回车键动态语义适配（跟随目标 `EditorInfo.imeOptions`）**：
   - 键帽文案与高亮色随宿主输入框动态变化：
     - `IME_ACTION_SEND` → 主色高亮 **`发送`**
     - `IME_ACTION_SEARCH` → 主色高亮 **`搜索`**
     - `IME_ACTION_GO` / `NEXT` / `DONE` → 分别显示 **`前往` / `下一项` / `完成`**
     - 多行文本框（`TYPE_TEXT_FLAG_MULTI_LINE` 且未设置 `IME_FLAG_NO_ENTER_ACTION`）→ 默认中性色 **`换行 ↵`**
   - 拼写态下按回车：直接上屏原始英文拼写（与桌面端一致）；空闲态下按回车：执行 `performEditorAction` 或发送 `\n`，并立即结束当前句上下文与联想。
3. **语音权限、下载引导与预览/取消/确认流**：
   - **首次点击 `[🎤]` 或长按空格**：
     - 若无 `RECORD_AUDIO` 权限 → 在键盘区上方弹出轻量引导卡片（说明「语音识别完全在本地离线处理，绝不上传录音」+ `[去授权]` / `[暂不]`，永久拒绝时引导跳转系统应用权限页）；
     - 若未下载离线语音包 → 弹出精简选择卡片：**`下载标准流式包 (~95 MB，推荐)`** / **`改用系统语音兜底`**（明确标注系统语音可能联网并探测端侧可用性），下载中直接在键盘顶部显示细进度条与 `[取消]`，不影响继续打字。
   - **语音录音与确认流**：
     - **按住空格（≥ 280 ms）**：进入按住说话态，实时流式预览文字展示在语音面板顶部；**松手即确认上屏**，**手指上滑 ≥ 48dp 进入红色「松手取消」态**（松手直接丢弃不插入任何文字）。
     - **单击 `[🎤]`**：进入免提口述态，底部提供 `[取消]`、`[🎤 完成并上屏]`、`[清空重说]` 三个明确按钮；`Silero VAD` 静音 2.5 秒自动触发完成并上屏。
   - **会话隔离与安全撤销边界**：
     - 切换输入框（`onStartInput` / `onFinishInput`）或切后台时，**强制停止录音并丢弃上一会话未上屏的语音预览**；
     - 语音上屏后展示 5 秒快捷胶囊 `[撤销]`（及可选 `[AI 顺句]`）；点击 `[撤销]` **仅校验并删除当前会话内通过 `getTextBeforeCursor` 确认完全匹配的刚插入文本**，若光标已移动或文本不匹配则安全忽略，绝不误删用户原有内容。
4. **双拼学习辅助无缝延续**：
   - 继承桌面端招牌能力，键盘键帽支持在设置中一键开关「双拼韵母提示 / 鹤形字根提示」，并同步支持桌面端移植过来的深浅色主题与自定义配色。

---

## 5. 性能、耗电与内存极致优化规范

### 5.1 内存优化（防 LMKD 杀进程）
- **常驻内存目标**：日常纯打字 **PSS ≤ 30 MB**；语音识别峰值 **≤ 180 MB**；键盘收起后 **≤ 25 MB**。
- **零堆词库与语法**：`lexicon.bin` 与 `ngram.bin` 全程使用原生 `mmap(PROT_READ, MAP_SHARED)` 映射，不占 Java/Kotlin Heap。
- **严格懒加载与统一卸载策略（兼容 Android 14+）**：
  - 语音模型（ONNX Session）仅在首次触发语音时加载；
  - 统一以 `onFinishInputView()` 键盘隐藏后 **45 秒**空闲倒计时作为主卸载触发器，到期立即销毁 ONNX / llama Native Session 释放全部权重内存；
  - 监听 `Application.onTrimMemory`：**兼容 Android 14+ 不再回调 `TRIM_MEMORY_RUNNING_LOW` 的变化**，改为响应 `TRIM_MEMORY_UI_HIDDEN` 与 `TRIM_MEMORY_BACKGROUND`（以及 `onLowMemory`）立即卸载全部非核心模型与缓存。
- **渲染零 GC**：键盘主体使用单个自定义 `KeyboardCanvasView` 绘制，预缓存主题色板、静态键帽底图 `Bitmap` 与 `Paint`，按键高亮只局部重绘单个键帽区域，`onDraw` 内**零对象分配**。

### 5.2 耗电优化（目标：待机 0 耗电、打字不发热）
- **零后台驻留**：不申请 `WAKE_LOCK`，不启前台常驻服务，不跑后台轮询；键盘隐藏时取消所有协程与定时器。
- **录音防漏电保护**：`AudioRecord` 严格绑定语音态生命周期，任何切后台、锁屏、焦点丢失（`onFinishInput`）或静音超时（2.5s / 单次上限 60s）强制立刻 `stop()` 并 `release()` 麦克风硬件。
- **推理线程限流**：ONNX / llama 推理线程数严格限制为 `min(4, max(2, cpuCores / 2))` 并绑中/大核，避免全核满载导致掉电与发热。

### 5.3 性能与跟手度优化（目标：按键延迟 < 8 ms，120Hz 满帧）
- **O(1) 触控命中**：按键区域用预计算网格坐标查找，不使用几十个嵌套 `View` / `Button`。
- **异步解耦**：按键解码（< 1 ms）同步返回保证零延迟；音频采集、VAD、ASR 推理、云端请求全部运行在 `Dispatchers.Default` / 独立 Native 线程，主线程只负责 `Canvas` 绘制与 `InputConnection.commitText`。
- **原生硬件触感**：使用 `View.performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP)`，避免老式 `Vibrator` 阻塞主线程。

---

## 6. 建议分阶段路线与验收条件

| 阶段 | 核心交付 | 验收条件 (`[Gemini]` 验收基准) |
| :--- | :--- | :--- |
| **Phase 1：极速输入核** | Android `InputMethodService` + `KeyboardCanvasView` + Core 引擎接入（8 大双拼/全拼/音形 + `lexicon.bin` + `ngram.bin`）+ 主题切换 | 冷启动弹键盘 < 120 ms；按键到候选刷新 < 8 ms；常驻内存 PSS < 30 MB；收起键盘后后台 CPU 占用 0% |
| **Phase 2：离线流式语音** | 接入 `sherpa-onnx`（Zipformer 流式 + Silero VAD + 自动标点）+ 长按空格说话 & 语音面板 + 一键下载语音包 | 边说边出字延迟 < 200 ms；自动补标点；静音 2.5s 自动停录；键盘收起 45s 后内存回落 < 30 MB |
| **Phase 3：触控容错与按需 AI** | 26 键邻键空间容错 + 快捷短语/剪贴板胶囊 + 语音后一键 `[AI 顺句/翻译]`（优先云端 API，可选本地兜底） | 拇指轻微按偏可正常出词；无网环境下语音与基础打字 100% 可用；全程零候选跳变 |

---

## 7. 冻结真机验收基线样例集（供真机基准测试，不参与调参）

<!-- [Gemini] 冻结 Android 首版验收样例，供 GPT 真机测量冷启动、末键刷新、PSS 与语音延迟。 -->

1. **长句解码基线（全拼 / 小鹤双拼）**：
   - `qingcangtianbianzhongjian` → `请苍天辨忠奸`
   - `womenjintiantianqibucuo` → `我们今天天气不错`
   - `wotingtianyouming` → `我听天由命`
   - `mingtianxiawusandiankaihui` → `明天下午三点开会`
   - `bangwobazhegewenjianfageita` → `帮我把这个文件发给他`
2. **26 键邻键容错基线（Phase 3）**：
   - `zhingguo`（o→i 偏移）→ 首屏含 `中国`
   - `shuangpkn`（i→k 偏移）→ 首屏含 `双拼`
3. **离线语音基线（Phase 2）**：
   - 短句口述（5 秒内中文）首字延迟 < 200 ms，停顿 2.5s 自动结束；
   - 中英混说（「帮我 review 一下这个 PR 的代码」）正确保留英文词并自动加句末标点；
   - 切出聊天框立即释放麦克风，键盘隐藏 45 秒后真机 `dumpsys meminfo` PSS 回落 ≤ 30 MB。
