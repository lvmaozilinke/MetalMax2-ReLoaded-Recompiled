# Metal Max 2: Reloaded（NDS）静态重编译版

将 NDS 游戏 **重装机兵2：重装上阵（Metal Max 2: Reloaded）** 的 ARM9 / ARM7 代码及 Overlay 静态重编译为 C# / .NET 10，并通过 `NTRModern`、`LibRecomp`、Vulkan `NDSRenderer` 与 SDL3 + RmlUi 原生 UI 在 Windows 上运行。

> 本项目仅包含重编译框架与源码，**不包含 ROM、存档、固件（BIOS/firmware）或任何从 ROM 提取的数据**。运行前请自备合法拥有的 ROM。

## 目录结构

| 路径 | 说明 |
| --- | --- |
| `runtime/` | DS 硬件模型（`NTRModern`）、重编译运行时（`LibRecomp`）与 Vulkan 渲染器（`NDSRenderer`） |
| `src/host/` | Windows 宿主、SDL3 窗口与测试挂钩（主工程 `mm2r.csproj`） |
| `src/ui/` | C++20 原生 UI（SDL3 + RmlUi） |
| `src/recompiled_lib/`、`src/recompiled_lib_arm7/` | 重编译产物工程包装（实际生成代码位于 `build/recompiled/`，不随仓库提供） |
| `tools/` | `RomPrep`（ROM 预处理/解压）、`NDSRecomp`（ARM9/ARM7 静态重编译器）及辅助脚本 |
| `recomp/` | 重编译配置（`arm9.toml`、`arm7.toml`、xmap、函数修正表） |
| `build.ps1` | 一键准备 ROM、重编译并发布到 `dist\` |

## 构建环境

- Windows 10/11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Visual Studio 2022+（含 C++ 工具链与 CMake）或 CMake + Ninja，用于编译 `src/ui`
- Python 3.11（仅用于 `tools/apply_ov0_patch.py`）

## 构建

1. 准备自有 ROM，并在本地生成 OV0 解密镜像 `recomp/ov0_full.bin`（该文件由 ROM 派生，未随仓库提供）。
2. 在项目根目录执行：

```powershell
.\build.ps1 -RomPath "D:\path\to\your\Metal Max 2R.nds"
```

`build.ps1` 会依次执行：

1. `RomPrep`：解压 ROM 内的 ARM9 / Overlay 并生成预处理镜像 `build/mm2r_for_recomp.nds`；
2. `apply_ov0_patch.py`：把本地 `recomp/ov0_full.bin` 写回预处理镜像；
3. `NDSRecomp`：按 `recomp/*.toml` 生成 `build/recompiled/ARM9` 与 `ARM7` 的重编译 C# 源码；
4. 编译原生 UI 并发布 `dist\mm2r.exe`。

若只想重新发布（已有重编译结果），可跳过重新生成：

```powershell
.\build.ps1
```

## 运行

```powershell
.\dist\mm2r.exe
```

首次运行需要把 ROM 放在程序同目录的 `data\mm2r.nds`，或通过界面选择已校验的 ROM。存档位于 `dist\data\saves\mm2r.sav`。

## 说明

- 默认配置针对简体中文意译 ROM 版本；其他版本需自行调整 `src/host/Program.cs` 中的 `RomSha1`、`DefaultRomPath` 以及 `recomp/` 下的符号配置。
- 仓库不包含任何 ROM、电子游戏存档、Nintendo DS 固件/BIOS 文件及 `ov0_full.bin` 等 ROM 派生数据。
