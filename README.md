# MBTL 称号解锁器 · MELTY BLOOD: TYPE LUMINA Title Unlocker

<!-- badge 指向 github.com/Ibuki-su1KA/mbtl-title-unlocker -->
[![build](https://github.com/Ibuki-su1KA/mbtl-title-unlocker/actions/workflows/build.yml/badge.svg)](https://github.com/Ibuki-su1KA/mbtl-title-unlocker/actions/workflows/build.yml)
[![license: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![platform: Windows](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-lightgrey)

**给《MELTY BLOOD: TYPE LUMINA》(Steam) 的离线存档工具：一次性把角色成就计数器拉满，从而解锁绝大部分「特殊称号」。**

* 不注入游戏进程，不改游戏文件，不联网，不装驱程，不需要 .NET SDK。
* 全量自动备份 + 写后校验，改坏可以一键还原。
* 实测：**242 个特殊称号解锁 237 个（97.9%）**，剩下 5 个的条件由游戏运行时重算，只能实际游玩触发（见[已知限制](#已知限制)）。

> **只用于单机。** 不要在联机对战环境下使用任何存档修改或宏，账号风险自负。

---

## 目录

- [这是什么](#这是什么)
- [快速开始](#快速开始)
- [命令行（进阶）](#命令行进阶)
- [备份与还原](#备份与还原)
- [原理](#原理)
- [已知限制](#已知限制)
- [常见问题](#常见问题)
- [从源码构建](#从源码构建)
- [测试](#测试)
- [目录结构](#目录结构)
- [数据来源与致谢](#数据来源与致谢)
- [English quick start](#english-quick-start)
- [免责声明](#免责声明)

---

## 这是什么

游戏里每个角色都有一组「成就条件」（打赢多少局、某个招式命中多少次、COM 评级全通……），
达成后发放图标、CP、画廊、**特殊称号**。这些条件与进度都以整数计数器的形式存在存档里
（`_savedata1.dat`），本工具把这些计数器**一次性提到目标值**；游戏在下次进入单人模式时按这些计数器判定，把对应奖励发下来。

它做的事情只有三件：

1. 从存档里**还原出加密用的密钥流**（512 字节周期 XOR，存档里不含任何校验和）；
2. 按游戏自带的成就表，把每个角色的成就计数器写到「达成」值；
3. 重新加密写回，然后**把文件重新读出来解密比对**，确认每个字段都真的落在目标值上。

| | |
|---|---|
| 支持版本 | Steam 版 1.x 存档（`MB:TL-SaveData`，version 13） |
| 涉及文件 | `<游戏目录>\winsave\<SteamID>\_savedata1.dat`（595,543 字节，工具不改动文件大小） |
| 运行环境 | Windows 10 / 11 + 自带 PowerShell 5.1（无需安装任何东西） |
| 效果 | 242 个特殊称号解锁 237 个；图标 / CP / 画廊奖励同步满足 |

## 快速开始

1. **完全退出游戏**（任务栏和任务管理器里都不要有 `MBTL.exe`）。
2. 在 Steam 里给这个游戏**临时关闭 Steam Cloud**（库 → 右键游戏 → 属性 → 通用 → 取消勾选 Steam Cloud）。
   否则下次启动时云端的旧存档可能把修改覆盖掉。
3. 想用图形界面：双击 **`Unlock-Titles-Gui.cmd`**（按钮：预览 / 一键解锁 / 还原备份 / 查看进度）。
   或者继续用命令行菜单：双击 **`Unlock-Titles.cmd`**，按 `1`。

程序会自动找到 Steam 库里的游戏存档（装了多份时用时间最新的那份），显示路径，然后：

```
save        : D:\SteamLibrary\steamapps\common\MELTY BLOOD TYPE LUMINA\winsave\7656119...\_savedata1.dat
size        : 595,543 bytes, 1163 pages of 512 bytes (unchanged)
format      : "MB:TL-SaveData" version 13, marker 0x1234, keystream confidence 0.9856
table       : data\achievement-slots.csv (683 counters, 22 characters)
counters    : 578 to raise, 194 already satisfied, 0 out of range
com ratings : 89 of the 92 per difficulty slots (131-134) set to 8
backup      : C:\Users\你\AppData\Local\MbtlTitleUnlocker\backups\_savedata1.dat.5579030b.bak_20261204_154110
verify      : 578 of 578 counters readable at target value
```

4. 启动游戏 → **先进入「单人游戏 / SINGLE PLAY」对局一次**（进模式即可，不用真打完），
   让游戏重新判定并发放奖项；之后再去 **收藏 / 称号** 查看，称号会在这一步出现在列表里。

   > 直接站在主菜单翻「收藏」是看不到的：称号是**运行时事件发放**，不是读档时按文件内容直接展开的。
   > 所以「进一次单人模式」这一步不能跳过。

   满意的话把 Steam Cloud 重新打开即可。

> 想先确认会改什么，用菜单 `2)` 预览（`--dry-run`，不写盘）；想看当前进度用 `3)`。

## 命令行（进阶）

`Unlock-Titles.cmd` 会把参数透传给 `scripts\Unlock-Titles.ps1`，底层是 `bin\MBTLSave.exe`。
构建后可以直接调 exe（`MBTLSave.exe --help` 查看全部命令）：

| 命令 | 作用 |
|---|---|
| `unlock <save>` | 一键解锁（默认读 `data\achievement-slots.csv`） |
| `info <save> [--table <csv>]` | 存档版本、密钥流置信度、每个角色的成就百分比与进度 |
| `patch <save> <off> <value>` | 改单个字段，`--bytes 1/2/4/8`、`--be`（大端） |
| `backup <save>` / `backups <save>` / `restore <save>` | 备份 / 列出备份 / 还原（默认最近一份），三者都支持 `--dry-run` |
| `derive <save> [--out key.bin]` | 只还原密钥流，不动存档 |
| `decrypt` / `dump` / `diff` | 解密、十六进制查看、两份存档对比（研究用） |
| `selftest` | 离线自测，不需要游戏和真存档 |

常用选项：

```text
--table <csv>      指定计数器表（默认 data\achievement-slots.csv）
--com-value <n>    COM 逐难度槽位 131~134 写多少（默认 8，`--no-com` 关闭）
--max-value <n>    单个计数器上限（默认 255）
--dry-run          只报告，不写盘
--no-backup        跳过自动备份（不推荐）
--backup-dir <dir> 指定备份目录
--verbose          列出每一个被抬高的计数器
--force            密钥流置信度不足或游戏在运行时仍然写入（不推荐）
```

示例：

```powershell
# 预览
.\bin\MBTLSave.exe unlock "D:\SteamLibrary\steamapps\common\MELTY BLOOD TYPE LUMINA\winsave\7656119...\_savedata1.dat" --dry-run --verbose

# 看进度
.\bin\MBTLSave.exe info "<save>" --table ".\data\achievement-slots.csv"

# 还原最近一次备份
.\bin\MBTLSave.exe restore "<save>"
```

退出码：`0` 成功，`1` 运行错误（存档未改或已回滚），`2` 命令用法错误。脚本化时可直接判断。

## 备份与还原

* 每次写入前自动备份到 `%LOCALAPPDATA%\MbtlTitleUnlocker\backups\`，
  文件名包含存档名、路径哈希和时间戳，多账号互不覆盖，**不会往游戏目录里丢文件**。
* 还原时会把当前存档另存为 `.before_restore_<时间戳>`，再放回备份，同样带校验。
* 想完全手工兜底：直接复制一份 `_savedata1.dat` 到别处即可，工具不改变文件大小和格式。
* 如果备份目录建不出来（用户目录被重定向、杀软拦截、换了用户身份运行），工具会明确告诉你用 `--backup-dir <dir>` 换目录，
  并说明存档没有被改动。

## 原理

存档**不是压缩、也不是带 IV 的加密，而是「定位置重复密钥流 XOR」**：

```
密文[i] = 明文[i] XOR 密钥流[i mod 512]
```

密钥流本身不存盘，但因为存档里绝大多数字节是 0，可以按 512 字节周期统计**每个位置上的众数**反推出来；
再用明文文件头做自检：魔术串 `MB:TL-SaveData`、版本号、标记 `0x1234`、长度字段与实际文件大小，四项都要对上
（实测平均置信度 0.9856，文件头 100% 命中）。
换句话说：**这个存档没有任何校验和，任何字段都可以精确改写**。

> 众数法有一个前提：该位置上「明文为 0」的块占多数。所以工具额外统计**每个位置的置信度**，
> 任何一个位置低于 0.80 就拒绝写入并要求人工确认（`--force`）—— 否则一个取错的密钥字节会安静地把计数器写成垃圾，
> 而写后校验用的是同一个错误密钥，发现不了。

计数器位置则是「页 + 记录 + 槽位」的定长结构：明文按 512 字节分页，从第 44 页起每个角色占 4 页，
记录内 `0x108` 起是**大端 u16** 槽位数组，索引是游戏成就表里的 `savedataSlot - 1`。
一条记录 2048 字节，所以物理上最多 892 个槽位；超出的一律判为越界（否则会写进下一个角色的记录）。

> 顺带解释一个常见困惑：读档本身**不会**把称号列表展开。计数器达标后，游戏要在**运行时判定**时才发奖，
> 所以改完必须进一次单人游戏对局，称号才会出现（见[快速开始](#快速开始)第 4 步）。

完整推导过程、验证记录和仍未闭合的细节见 **[docs/SAVEFORMAT.md](docs/SAVEFORMAT.md)**。

## 已知限制

* **5 个称号拿不到**：Saber 的 `title_com_3`、`title_ach_3`，完全武装シエル的 `title_com_2`、`title_com_3`、`title_ach_3`。
  这三类条件（成就率 100%、COM 评级 A/S）是游戏**读档后按已发放收藏品和真实通关记录重算**的，
  槽位 130（COM 评级）写入会被忽略；实测把 131~134 逐难度评级顶到 8 也不会重算 130。
  拿法：用这两个角色各打一局 COMBO MISSION 拿到 A/S 评级，成就率自然回到 100%。
* **只能用于单机**。联机对战使用存档修改属于作弊，后果自负。
* 只针对当前存档格式（version 13）。如果游戏更新改变了布局，`info`/`unlock` 会先校验文件头，
  不匹配就直接报错退出，不会写坏存档。
* **密钥流置信度不足时会拒绝写入**（阈值 0.80，见上），这是有意的保守设计；`--force` 能绕过，但要自己承担风险。
  只在**确实要写盘**时检查：`--dry-run` 永远是预览（退出码 0），「全部已满足」的空跑也不会被拦。
  块数很少的合成/极小存档（< 200 页）本身统计噪声大，可能触发提示，这种场景用 `--force`。
* **超长路径未处理**：超过 260 字符的存档路径会报错（没有用 `\\?\` 前缀）。把游戏装在短路径下，或用 `-Save` 指定一个短路径副本。
* **只读属性的存档**：写入时会临时取消只读、写完后恢复，因此会短暂改变文件属性。
* **进程检查是 fail-closed**：如果系统不允许枚举进程（安全软件拦截等），工具会**拒绝写入**并提示确认后加 `--force`，
  而不是冒险在游戏还在跑的时候改档。
* **同一存档的并发写**：unlock / patch / restore 会用命名互斥量串行化（同一台机器上第二个实例会等 15 秒后报错退出），
  因此不会出现两个进程交错读改写。跨机器共享目录不在保护范围内。
* 手柄玩家不受影响（本工具不涉及输入）。

## 常见问题

**Q: 改完进游戏称号没变？**
按这个顺序查，绝大多数情况是第 1 条：

1. **有没有进过单人游戏？** 称号是运行时发放的，只站在主菜单翻「收藏」不会展开。
   进一次「单人游戏 / SINGLE PLAY」对局（进模式就行，打不打完都无所谓），再回去看。
2. 存档路径对不对？装了多份游戏时程序会自动选时间最新的那份，并把路径打印出来，先核对它。
3. Steam Cloud 关了吗？云端旧档会在启动时把你改的覆盖回去。
4. 还不行：菜单 `4)` 还原备份，然后到 Issues 反馈，附上 `unlock --dry-run --verbose` 的输出。

**Q: 会不会把存档改坏？**
写入流程是「解密 → 校验文件头 → 改字段 → 加密 → 备份 → 写盘 → 重新读回解密比对」，
校验不通过会直接报错并且不写盘；写后校验发现字段没落位会返回非 0 并提示备份位置。
即便如此，请把它当成「会动你存档的工具」，先在备份上验证。

**Q: 需要每次都跑吗？**
不需要。跑一次之后游戏只是正常累计，不会回退。只有当你掉了存档、换了账号或游戏更新重置时才需要再跑。

**Q: 会不会有反作弊 / 封号？**
游戏没有内存注入、没有联网校验，工具也不碰游戏进程。但「修改存档」本身可能违反用户协议，
**这是你自己承担的风险**，本仓库不为此背书。

## 从源码构建

只需要 Windows 自带的 C# 编译器，**不需要 Visual Studio、不需要 .NET SDK**：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1          # 产出 bin\MBTLSave.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test     # 构建 + 自测
```

`build.ps1` 依次尝试 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`、32 位版本和 PATH 上的 `csc.exe`。
源码是 C# 5 语法（.NET Framework 4.x 编译即可），无第三方依赖。

> 说明：本工具只更新存档里的数值，**不接触游戏可执行文件**，所以也不需要任何解包/加密库。
> 只有你想重新生成 `data\achievement-slots.csv` 时，才需要从自己的游戏里取一次官方成就表，
> 见 [data/README.md](data/README.md)。

## 测试

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-Tests.ps1
```

测试不需要游戏、不需要真存档：`MBTLSave selftest` 会现场造一份「已知密钥流的合成存档」，
跑完整的解锁流程并逐项断言（密钥流还原、大小不变、只抬高不降低、幂等、备份与还原、大端字节序、
COM 槽位、记录越界、同秒备份、写后校验严格性、畸形 CSV、弱密钥流拒写、只读存档还原、不等长 diff、并发互斥、预览一致性、进程检查 fail-closed、全命令 dry-run、未知选项拒绝、UTF-16 表、备份目录错误可读、发布包布局等，共 121 项）。CI 在 windows-latest 上跑同一套。

## 目录结构

```text
mbtl-title-unlocker\
  Unlock-Titles.cmd        双击入口（中文菜单）
  build.ps1                用系统自带 csc 构建 bin\MBTLSave.exe
  src\                     全部 C# 源码（.NET Framework 4.x，无第三方依赖）
    Program.cs             CLI 入口与帮助
    Commands.cs            各子命令实现
    SaveFile.cs            密钥流还原 / 解密 / 加密 / 文件头校验
    AchievementTable.cs    计数器表读取与「页+记录+槽位」寻址
    Unlocker.cs            写哪些字段、只抬高不降低、写后校验
    Backup.cs              备份命名 / 列举 / 取最新
    SaveLock.cs            同一存档的并发写串行化（命名互斥量）
    SelfTest.cs            合成存档自测
    Bytes.cs, CommandLine.cs
  data\achievement-slots.csv  683 个计数器（角色号, 槽位, 需要次数）
  tools\Import-GameData.ps1   从自己的游戏数据重新生成上表
  scripts\
    Unlock-Titles.ps1      中文交互菜单 + 参数模式
    MbtlLocate.ps1         定位 Steam 库、游戏目录、存档、检查游戏是否在跑
  tests\Run-Tests.ps1        构建 + 自测 + CLI + 脚本语法
  docs\SAVEFORMAT.md         存档格式与推导过程
```

## 数据来源与致谢

* 存档格式、槽位映射与解锁效果全部来自本仓库作者的实测（方法见 `docs/SAVEFORMAT.md`）。
* 成就定义原始表（`System/str_*/Achievement.csv`）是游戏资源，**不在本仓库分发**；
  仓库只携带由它转换出的整数映射表，转换脚本是 `tools/Import-GameData.ps1`。
* 想自己解包游戏资源，[Ekey/MBTL.BIN.Tool](https://github.com/Ekey/MBTL.BIN.Tool) 很好用，本仓库不包含它的代码。
* `MELTY BLOOD: TYPE LUMINA` 及相关资源版权归 TYPE-MOON / French-Bread / Lasengle 所有。

## English quick start

An offline save tool for **MELTY BLOOD: TYPE LUMINA** (Steam). It raises the per character
achievement counters in `_savedata1.dat`, which makes the game grant almost every
"special title" (242 titles: 237 unlock in testing; the remaining 5 depend on values the game
recomputes on load, e.g. COM rank, so they need real play).

1. Close the game completely and switch **Steam Cloud off** for this game.
2. Double click `Unlock-Titles.cmd` and pick `1` (the UI is Chinese; `2` is dry run).
3. The tool finds your save, backs it up to `%LOCALAPPDATA%\MbtlTitleUnlocker\backups`,
   writes the changes and verifies them by re-reading the file.
4. Start the game and **enter a SINGLE PLAY match once**. Titles are granted by a runtime check,
   not expanded when the save is loaded, so browsing Gallery right from the main menu shows nothing.
   After that match, check Gallery / Titles.

Command line (after `build.ps1`):

```powershell
.\bin\MBTLSave.exe unlock "<path>\_savedata1.dat" --dry-run --verbose   # preview
.\bin\MBTLSave.exe unlock "<path>\_savedata1.dat"                       # apply
.\bin\MBTLSave.exe info "<path>\_savedata1.dat" --table .\data\achievement-slots.csv
.\bin\MBTLSave.exe restore "<path>\_savedata1.dat"                      # undo
```

Build: `.\build.ps1` (uses the C# compiler bundled with Windows, no SDK needed).
Test: `.\tests\Run-Tests.ps1` (no game required).

The save is `cipher[i] = plain[i] XOR keystream[i mod 512]` with no checksum, so fields can be
rewritten precisely; see [docs/SAVEFORMAT.md](docs/SAVEFORMAT.md) for the full write-up.

## 免责声明

本项目仅供学习存档格式、离线单机自用。作者不对任何账号风险、存档损坏或协议争议负责；
使用前请自行备份，**不要用于联机对局或任何商业用途**。代码以 MIT 许可发布，见 [LICENSE](LICENSE)。
