# Metal Max 2: Reloaded（NDS）静态重编译版

将 NDS 游戏 **重装机兵2：重装上阵（Metal Max 2: Reloaded）** 的 ARM9 / ARM7 代码及 Overlay 静态重编译为 C# / .NET 10，并通过 `NTRModern`、`LibRecomp`、Vulkan `NDSRenderer` 与 SDL3 + RmlUi 原生 UI 在 Windows 上运行。

> 本项目仅包含重编译框架与源码，**不包含 ROM、存档、固件（BIOS/firmware）或任何从 ROM 提取的数据**。运行与编译前请自备合法拥有的 ROM。

## 支持的 ROM

本项目目前只适配以下简体中文意译 ROM（`build.ps1` 也会把这个 ROM 复制到 `dist\data\mm2r.nds`）：

| 项目 | 值 |
| --- | --- |
| 文件名 | `重装机兵2R意译版（臭鼬蓝蛙）.nds` |
| 文件大小 | `67108864` 字节（64 MiB） |
| SHA1 | `1b322d7e4e3ebbefa57d5994944697b81b43c538` |
| SHA256 | `e3dfbd130ce094bd1b06367ae8da6c53de648eb17b1c6d138f6f6c291e68ac78` |

校验命令（PowerShell）：

```powershell
Get-FileHash -Algorithm SHA1 ".\重装机兵2R意译版（臭鼬蓝蛙）.nds"
```

> 仅支持上表中的 ROM。其他版本（日版原版、其他汉化版等）的 SHA1、Overlay 地址和符号表不同，不能直接使用本仓库的 `recomp/` 配置与游戏内校验；需要自行适配 `src/host/Program.cs` 与 `recomp/` 后再使用。

## 目录结构

| 路径 | 说明 |
| --- | --- |
| `runtime/` | DS 硬件模型（`NTRModern`）、重编译运行时（`LibRecomp`）与 Vulkan 渲染器（`NDSRenderer`） |
| `src/host/` | Windows 宿主、SDL3 窗口与测试挂钩（主工程 `mm2r.csproj`） |
| `src/ui/` | C++20 原生 UI（SDL3 + RmlUi） |
| `src/recompiled_lib/`、`src/recompiled_lib_arm7/` | 重编译产物工程包装（实际生成的 C# 代码位于 `build/recompiled/`，不随仓库提供） |
| `tools/` | `RomPrep`（ROM 预处理/解压）、`NDSRecomp`（ARM9/ARM7 静态重编译器）、`build_ov0_full.py`（生成本地 OV0 解密镜像）等 |
| `recomp/` | 重编译配置（`arm9.toml`、`arm7.toml`、xmap、函数修正表）；`ov0_full.bin` 在首次构建时自动生成，不入库 |
| `build.ps1` | 一键准备 ROM、生成 OV0 镜像、重编译并发布到 `dist\` |

## 构建环境

- Windows 10/11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Visual Studio 2022+（含 C++ 工具链与 CMake），用于编译 `src/ui`
- Python 3.11 + `unicorn`：

```powershell
py -3.11 -m pip install unicorn
```

- 首次编译原生 UI 时，CMake 会通过 `FetchContent` 从 GitHub 下载 SDL3、FreeType、RmlUi，需要能访问 GitHub（或提前准备好本地源码缓存）。

## 构建

1. 准备上表中的 ROM（仓库不提供 ROM）。
2. 在项目根目录执行：

```powershell
.\build.ps1 -RomPath "D:\path\to\重装机兵2R意译版（臭鼬蓝蛙）.nds"
```

`build.ps1` 会自动完成：

1. `RomPrep`：解压 ROM 内的 ARM9 / Overlay，生成预处理镜像 `build/mm2r_for_recomp.nds`；
2. 若本地没有 `recomp/ov0_full.bin`，调用 `tools/build_ov0_full.py` 从预处理 ROM 生成该文件（自动完成 OV0 解密/代码块重建）；随后由 `tools/apply_ov0_patch.py` 写回预处理镜像；
3. `NDSRecomp`：按 `recomp/*.toml` 生成 `build/recompiled/ARM9` 与 `ARM7` 的重编译 C# 源码；
4. 编译原生 UI（如需要）并发布 `dist\mm2r.exe`，同时把 ROM 复制为 `dist\data\mm2r.nds`。

重新生成重编译代码可加 `-ForceRecomp`：

```powershell
.\build.ps1 -RomPath "D:\path\to\重装机兵2R意译版（臭鼬蓝蛙）.nds" -ForceRecomp
```

已有 `build\recompiled` 且 `recomp\ov0_full.bin` 已生成时，可直接运行 `.\build.ps1` 重新发布。

## 运行

```powershell
.\dist\mm2r.exe
```

首次运行需要把 ROM 放在程序同目录的 `data\mm2r.nds`，或通过界面选择已校验的 ROM（SHA1 必须匹配上表）。存档位于 `dist\data\saves\mm2r.sav`。

## 说明

- 仓库不包含任何 ROM、电子游戏存档、Nintendo DS 固件/BIOS 文件，以及 `recomp/ov0_full.bin` 等 ROM 派生数据；这些内容需要从你自备的合法 ROM 在本地生成。
- 请勿将 ROM、存档或 `recomp/ov0_full.bin` 提交到仓库（`.gitignore` 已做排除）。
