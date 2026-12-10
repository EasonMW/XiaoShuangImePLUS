# 小双输入法 (XiaoShuangIme)

一款**主打小鹤双拼与小鹤音形**的轻量级、跨平台架构中文输入法，基于 **.NET 10 Native AOT** 与纯 **Win32 + GDI+** 打造。

- **内存映射词库**：雾凇拼音和五笔 86 词库按需读取。首次建立缓存或更新词库时，内存会短暂升高，重建完成后会释放临时内存。
- **主打小鹤双拼 & 小鹤音形**：内置小鹤双拼与小鹤音形（前 2 码双拼 + 后 1～2 码鹤形首末字根），悬浮键盘同步显示双拼键位与鹤形字根口诀，边打边学零门槛。
- **主流方案全覆盖**：原生内置 **小鹤双拼、小鹤音形、微软双拼、自然码、搜狗双拼、智能ABC、紫光双拼、拼音加加** 全部 8 大主流双拼方案，支持自定义 JSON 规则导入导出。
- **双拼 + 全拼 + 简拼 + 全简混拼 + 五笔 86**：
  - 支持双拼与全拼同时混合输入，支持 `shm`→`什么`、`zmyang`→`怎么样`、`weishm`→`为什么`、`wmjttqbc`→`我们今天天气不错` 等简拼/全简混拼/整句实时补全。
  - 支持「只用全拼」模式，以及经典「五笔 86」与「五笔+拼音混输」。
- **智能自学习 & 自动更新词库**：
  - Top-K Beam Viterbi 整句解码、上屏后下一词智能联想、自动造词与纠偏强化学习。
  - 原生支持导入搜狗 `.scel` 细胞词库与 Rime/雾凇 `.dict.yaml` 词库，支持后台自动定期在线更新雾凇词库。
- **跨平台核心引擎**：`ShuangpinIme.NativeLib` 可编译为标准 C-ABI 动态库（`.dll` / `.dylib` / `.so`），附带 [`shuangpin_ime.h`](src/ShuangpinIme.NativeLib/include/shuangpin_ime.h)，为 Windows TSF、macOS IMKit、Linux Fcitx5 做好接入准备。

## 快速安装（Windows）
前往 [Releases](../../releases) 下载最新的 `XiaoShuangIme_Setup_x.y.z.exe` 一键安装即可（免管理员权限，默认静默驻留通知栏，开始打字自动弹出键盘提示）。

软件启动时会自动检查 GitHub Release，运行期间每 24 小时再检查。发现新版本后通过通知栏提示，也可在设置中手动查看。确认更新后，程序校验安装包的 SHA-256，启动安装程序，并在安装完成后重新打开小双输入法。

词库自动更新默认开启。程序在启动时和运行期间每小时检查一次，默认距离上次成功更新满 7 天才下载。

## 常用快捷键
| 快捷键 | 功能 |
| :--- | :--- |
| `左 Shift` 单击 / `Ctrl + Alt + Space` | 快速切换 中 / 英 |
| `Space` / `1-9` | 上屏高亮或指定候选词 |
| `Enter` | 直接上屏原始英文 |
| `[` / `]` 或 `-` / `=` 或 `,` / `.` | 候选词上一页 / 下一页 |
| `Ctrl + Alt + P` | 开启 / 关闭键盘提示悬浮窗 |
| `Ctrl + Alt + T` | 切换键盘提示鼠标穿透 |

当 Windows 的中文输入法提供中英文状态时，小双会跟随该状态。使用纯英文键盘时，仍可单独切换小双的输入模式。打字评分按实际输入统计，暂停时保持上次结果。

## 本地构建

构建需要 .NET 10 SDK 10.0.405 或更新的 .NET 10 SDK。

```powershell
# 运行核心引擎测试
dotnet run --project tests/ShuangpinIme.Core.Tests

# Native AOT 编译 Windows 单文件
dotnet publish src/ShuangpinIme.Windows -c Release -r win-x64

# Native AOT 编译跨平台 C-ABI 动态库
dotnet publish src/ShuangpinIme.NativeLib -c Release -r win-x64
```

## 开源词库致谢
- 拼音词库：[iDvel/rime-ice（雾凇拼音）](https://github.com/iDvel/rime-ice)
- 五笔词库：[rime/rime-wubi](https://github.com/rime/rime-wubi)

<!-- [GPT] 记录离线语法模型的安装方式与来源。 -->
可在「设置 → 词库」按需下载由 amzxyz 等贡献者维护的[万象简体离线语法模型](https://github.com/amzxyz/rime-wanxiang-data/releases/tag/LTS)（约 384 MB）。输入时使用本地内存映射查询。模型格式参考 [librime-octagram](https://github.com/lotem/librime-octagram)。
