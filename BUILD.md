# RimRacing 0.5.0 · 从源码编译 / Building from source

[安装已编译版本 / Install the release](https://github.com/z-whan/RimRacing/releases/tag/v0.5.0) · [素材署名 / Credits](CREDITS.md)

## 简体中文

此快照包含正式版 C# 源码、模组定义、语言文件及运行资源。游戏程序集与 Harmony 由本机提供。请在 Mods 目录外解压或克隆，在 Windows 上使用 PowerShell 7.6 或更新版本（主程序集使用 7.7.1 编译）在仓库根目录运行下方命令。替换示例路径，GamePath 应指向包含 Assembly-CSharp.dll 的 RimWorld 1.7 安装目录。Harmony 与游戏位于同一个 Steam 库时，可省略 HarmonyPath。

编译成功后会生成 Assemblies/RimRacing.dll。按 [安装说明](INSTALL.md) 放置模组，确保 About、Assemblies 和其他运行目录位于同一层。切换到本地版本前先备份存档并停用工坊副本。

## English

This snapshot contains the release C# sources, definitions, translations and runtime assets. Supply the game and Harmony assemblies locally. Clone or extract outside Mods and run the following command from the repository root in PowerShell 7.6 or later on Windows (7.7.1 for the shipped main DLL). Replace the sample paths. GamePath must point to the RimWorld 1.7 directory containing Assembly-CSharp.dll. Omit HarmonyPath if Harmony is installed in the same Steam library.

The build writes Assemblies/RimRacing.dll. Follow [INSTALL.md](INSTALL.md), keeping About, Assemblies and the other runtime directories together. Back up saves and disable the Workshop copy before switching to a local build.

    pwsh -NoProfile -File ./build.ps1 -GamePath "C:\Games\Steam\steamapps\common\RimWorld" -HarmonyPath "C:\Games\Steam\steamapps\workshop\content\294100\2009463077\1.7\Assemblies\0Harmony.dll"

## Source layout

- [Core](Source/Core) — 赛车模拟、赛事规则与赛道几何 / simulation, competition rules and circuit geometry
- [Integration](Source/Integration) — 游戏接口、界面和渲染 / RimWorld integration, UI and rendering
- [Presentation](Source/Presentation) — 赛事报、无线电与混音 / Racing Press, team radio and audio mixing

## 可选 3D 模块 / Optional 3D module

先完成主程序集编译。编译可选模块请使用 PowerShell 7.6（.NET 10）。下列两个模组路径指向各自根目录。用 IsoRim Waylith API 82 验证。
Build the main DLL first. Use PowerShell 7.6 (.NET 10) for this optional module. Pass the root directories of both mods. Tested with IsoRim Waylith API 82.

    pwsh -NoProfile -File ./Compat/IsoRim/build.ps1 -GamePath "C:\Games\Steam\steamapps\common\RimWorld" -HarmonyPath "C:\Games\Steam\steamapps\workshop\content\294100\2009463077" -IsoRimPath "C:\Games\Steam\steamapps\workshop\content\294100\3819577715"
