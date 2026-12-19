# KgmBatch

KgmBatch 是一款 Windows 批量音频转换工具，支持 **KGM、KGMA、VPR 和 KGG**。把文件拖进窗口，选好保存位置，即可批量导出。程序保留源文件，遇到同名输出会自动编号。

[下载发布版](https://github.com/Blizzard311/KgmBatch/releases) · [反馈问题](https://github.com/Blizzard311/KgmBatch/issues) · 由 [Blizzard311](https://github.com/Blizzard311) 开发和维护

## 快速开始

1. [下载 KgmBatch.exe（v1.1）](https://github.com/Blizzard311/KgmBatch/raw/refs/tags/v1.1/KgmBatch.exe)，放到一个单独的文件夹。可在[最新正式版](https://github.com/Blizzard311/KgmBatch/releases/latest)页面查看更新说明。运行需要 Windows 和 .NET Framework 4.x，无需安装 .NET SDK。
2. 按下表确认所需组件后，双击 `KgmBatch.exe`。将音频文件或文件夹拖入窗口，也可以点击「添加文件」或「添加文件夹」。
3. 确认输出位置，点击「开始转换」。默认保存在各自的源文件夹。想把结果集中保存，可先点击左侧「选择文件夹」。
4. 在队列中选中已完成的文件，点击「打开输出位置」。转换失败时，将鼠标悬停在最后一列即可查看完整原因。

| 输入格式 | 运行前需要准备什么 |
| --- | --- |
| KGM、KGMA、VPR | 无需额外组件，可以忽略左侧的 KGG 提示。 |
| KGG | 从本机酷狗客户端目录复制兼容的 **32 位** `infra.dll`，放在 `KgmBatch.exe` 旁。内置辅助程序还需要在当前 Windows 用户的酷狗曲库中找到对应记录。 |

请只使用可信来源的程序和 DLL。KgmBatch 不附带 `infra.dll`。即使在 64 位 Windows 上，内置的 KGG 辅助程序也需要 32 位 DLL。

![KgmBatch 主窗口，左侧为输出位置和 KGG 支持状态，右侧为转换队列](docs/kgmbatch.png)

## 使用提示

- **添加文件夹**　只扫描所选文件夹的第一层。直接双击启动时，程序会自动载入与 EXE 同目录的受支持文件，等待你点击「开始转换」。
- **输出格式**　程序根据内容识别 FLAC、MP3、Ogg、M4A 和 WAV（含 RF64）。输出保留原音频格式，不能指定转成 MP3 或提升音质。
- **同名文件**　如果已有 `晨光.flac`，新文件会保存为 `晨光 (2).flac`。
- **查找结果**　默认目录不可写时，程序会依次尝试源目录、系统音乐目录和临时目录下的 `KGM解密输出` 子目录。请通过「打开输出位置」确认实际路径。
- **取消与重试**　取消后，已保存的文件会保留。在同一队列中再次点击「开始转换」，只处理待转换、失败或已取消的文件。要重新处理已完成的文件，先移除再添加。

## 常见问题

### 放好 infra.dll 后，为什么 KGG 仍然失败？

查看左侧「KGG 支持」和队列里的失败原因。如果提示位数不匹配或缺少必要接口，请核对 DLL 版本。如果已识别 DLL，请确认在当前 Windows 用户下能用本机酷狗正常播放该曲目，且本地曲库有对应记录。

如果转换过程中连续两分钟没有音频输出更新，程序会停止该批 KGG 任务并提示超时。

程序目录内的 `kgg-dec.exe` 或 `酷狗kgg转换.exe` 会优先于内置版本运行。升级时建议使用干净的文件夹，避免误用旧版辅助程序。

### 为什么出现「FLAC 末帧校验或采样数不符」？

这表示程序无法确认音频末尾是否完整。请先检查源文件是否下载完整。校验失败时，程序会保留源文件并跳过保存。

如果文件头声明了总采样数且末帧校验与采样数均吻合，程序可以跳过末帧之后最多 2 MiB 的附加数据。末帧检查不覆盖整首音频。

### 为什么 MP3、Ogg 或 WAV 会提示数据不完整？

保存前，程序会检查 MP3 是否短于 Xing/Info 头声明的长度、Ogg 音频页是否连续且有结束页，以及 PCM 或浮点 WAV 是否包含完整的采样帧。发现异常时，程序会保留源文件并跳过保存。请检查下载是否完整，再重试失败的曲目。

这些检查无法发现所有损坏。例如，部分 MP3 没有记录音频总长度。

### 在 4K 屏幕上看起来模糊怎么办？

Windows 10 和 11 下，主窗口和许可窗口会跟随显示器缩放。如果曾在 EXE 的「属性 → 兼容性 → 更改高 DPI 设置」中强制使用「系统」或「系统（增强）」，请取消该覆盖设置后重启程序。

## 隐私与更新

音频处理在本机完成。打开图形界面时，程序会在后台向 GitHub 查询最新正式版。请求包含当前程序版本，不会上传音频、文件名或路径。遇到接口限流或连接超时，程序会尝试通过本项目的 GitHub 发布页查询。每次请求的超时设置为 6 秒。

发现新版本后，程序会询问是否打开发布页，由你手动下载并替换程序。自动检查失败时不会弹窗，也不影响转换。你可以随时点击窗口底部的「检查更新」重试。从 v1.0.0 升级且未收到提示时，请直接访问[最新正式版](https://github.com/Blizzard311/KgmBatch/releases/latest)。

反馈问题时，请注明程序版本、Windows 版本、输入格式和完整错误提示。请隐去个人路径，不要上传曲库数据库、专有 DLL 或无权分享的音频。

## 第三方组件与使用声明

| 组件 | 用途 | 许可 |
| --- | --- | --- |
| [KgmWasm](https://github.com/nullptr-0/KgmWasm) · nullptr-0 | KGM、KGMA 和 VPR 处理逻辑的 C# 移植 | [Apache License 2.0](src/APACHE_LICENSE) |
| [kgg-dec v0.5.1](https://git.unlock-music.dev/um/kgg-dec) · LSR | 内置 KGG 辅助程序，经过兼容性和稳定性调整 | [MIT License](src/KGGDEC_LICENSE) |
| [LLVM-MinGW](https://github.com/mstorsjo/llvm-mingw) | 构建内置辅助程序 | [工具链及运行库许可](src/KGGDEC_TOOLCHAIN_LICENSE) |

感谢原作者及所有贡献者。点击主窗口底部的「第三方许可」可查看完整版权声明和许可原文。表中许可分别适用于对应组件。

KgmBatch 由 Blizzard311 独立开发和维护，与酷狗音乐及其关联公司不存在隶属、合作或授权关系。本项目不包含、不分发酷狗音乐客户端及其专有组件。相关名称、商标及知识产权归各自权利人所有。

请仅在法律允许的范围内处理您拥有合法权利或已获得必要授权的音频文件。请勿侵犯他人著作权、未经授权规避访问限制或非法传播音频。本软件按现状提供，在适用法律允许的范围内，不提供任何明示或暗示的担保。

## 命令行与开发

<details>
<summary>使用 PowerShell 批量处理</summary>

在程序目录中运行以下命令。

```powershell
$process = Start-Process -FilePath .\KgmBatch.exe -ArgumentList '--batch' -Wait -PassThru
$process.ExitCode
```

`--batch` 只处理 EXE 同目录的文件。正常完成或没有可处理的文件时返回 `0`，有文件失败或辅助程序报告错误时返回 `1`。目录可写时，每次运行会覆盖同目录的 `一键解密.log`。日志可能包含本机路径和文件名。

`KgmBatch.exe --license` 输出许可全文。两种命令行模式都不会检查更新。

</details>

<details>
<summary>从源码构建与运行测试</summary>

安装 .NET 8 SDK，在仓库根目录运行以下命令。

```powershell
dotnet build src/KgmBatch.csproj -c Release
```

产物位于 `src/bin/Release/net40/KgmBatch.exe`。常规构建直接嵌入仓库中的 `src/KGGDEC`，无需另装 C++ 编译器。

如需重建辅助程序，请准备包含[固定提交](https://github.com/lizipeng0013/kgg-dec.mirror/tree/04c6d1f27f4b307060a0a7a06a5d6c37d6992962)的 kgg-dec 源码仓库和 LLVM-MinGW `20261202` 的 `msvcrt` 版本。在安装了 Git、tar、patch 和 cmp 的环境中运行以下命令，然后重新构建主程序。

```sh
sh src/build-kgg-helper.sh /path/to/kgg-dec /path/to/llvm-mingw/bin/i686-w64-mingw32-clang++
```

脚本核对上游版本和 MIT 许可原文，再应用 `src/KggHelper.patch`。补丁包含文件读写检查、扩展名大小写兼容、数据库错误处理、线程同步和 32 位计算溢出修复。

在 Windows 上检查版本比较、发布页重定向和 100% 至 250% 的显示缩放。

```powershell
dotnet build tests/UpdateChecks.csproj -c Release
.\tests\bin\Release\net40\UpdateChecks.exe
dotnet build tests/DpiChecks/DpiChecks.csproj -c Release
.\tests\DpiChecks\bin\Release\net40\DpiChecks.exe .\src\bin\Release\net40\KgmBatch.exe
```

在装有 Python 3、Mono 和 FFmpeg 的 Linux 环境中运行批处理测试。

```sh
python3 tests/check_batch.py src/bin/Release/net40/KgmBatch.exe
```

测试使用合成音频和模拟辅助程序，检查输出内容、截断和缺页检测、失败计数、同名保护和许可全文。真实 KGG 环境的兼容性需要在 Windows 上单独验证。

</details>
