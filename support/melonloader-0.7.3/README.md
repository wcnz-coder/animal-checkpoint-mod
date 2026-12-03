# 修复 `Failed to Download Cpp2IL`

适用：Windows x64、已安装 MelonLoader 0.7.3 的《Climber Animals: Together》（Unity 2022.3.9）。

1. 从 [v1.2.0 Release](https://github.com/wcnz-coder/animal-checkpoint-mod/releases/tag/v1.2.0) 下载 **ClimberAnimals-MelonLoader-0.7.3-Cpp2IL-Repair.zip**，完整解压。
2. 关闭游戏和报错窗口。右键 `Repair.cmd`，以管理员身份运行。输入包含 `Climber Animals Together.exe` 的游戏目录，不是 `Mods` 目录。
3. 看到 `OFFLINE REPAIR COMPLETE` 后从 Steam 启动游戏，等 MelonLoader 完成程序集生成。

修复包附带 Cpp2IL 和对应插件。如果游戏已有正确的 Unity 依赖，会直接复用；否则脚本会获取上游的 **[Managed.zip（Unity 2022.3.9）](https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/download/2022.3.9/Managed.zip)**，约 1.9 MB。故障电脑不方便联网时，可在另一台电脑下载这个文件，**不要解压**，把它放在 `Repair.cmd` 旁边再运行；这种用法不需要联网。

脚本只修改 MelonLoader 的程序集生成器依赖和版本配置，不替换游戏本体、Mod 或存档。覆盖的旧文件放在 `MelonLoader/Dependencies/Il2CppAssemblyGenerator/OfflineRepair-Backup-*`。如果之后只卡在 MelonLoader 的 RemoteAPI 查询，在原 Steam 启动参数后追加 `--melonloader.agfoffline`。

来源：[Cpp2IL 2022.1.0-pre-release.21](https://github.com/SamboyCoding/Cpp2IL/releases/tag/2022.1.0-pre-release.21)（MIT 许可随包附带）、[LavaGang Unity Dependencies 2022.3.9](https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/tag/2022.3.9)、[MelonLoader v0.7.3](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3)。Unity 程序集由上游提供，未收录到本仓库或 GitHub 修复包。
