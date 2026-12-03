# Climber Animals：存档点 + 攻击 Mod 合集

首次启动遇到 `Failed to Download Cpp2IL`：使用 [MelonLoader 0.7.3 修复包和安装说明](support/melonloader-0.7.3/README.md)，不必重装游戏或 Mod。

一个发布包包含 `AnimalTransferMod.dll` **1.2.1** 和未经修改的 `ClimberAttack.dll` **0.1.1**。存档点 Mod 基于 [AnimalTransferMod](https://github.com/crosakabc/climber-animal)（MIT）。现在也能在自己开的已就绪私房里传到好友身边；不移动好友，不提供手输坐标传送。攻击 Mod 厂件和源码固定在 [v0.1.1](https://github.com/wcnz-coder/climber-animals-attack-mod/releases/tag/v0.1.1)，收入本仓库的 `attack/` 目录。

- `Ctrl+S`：新一局进地图后，**第一次可立即放置**。同一局内，成功放置后才开始 **5 分钟**冷却。每人同时只保留一个点；再次成功放置会覆盖旧点。
- `Ctrl+Z`：直接传送到自己的存档点，可重复使用，不消耗存档点，也不重置冷却。
- 重新加载地图或切换到新的活动关卡会清除上一局的坐标和冷却。同一场景里换角色只清除坐标，不会刷新冷却。不再读取上一版写入本机的跨局冷却文件。
- 联机时各玩家分别安装、各管各的存档点。自己开房且角色的同步组件匹配时，从房主端执行自己的传送并清除旧的位置插值。普通客机只移动自己的本地角色，最终位置仍由房主的游戏同步决定。
- 攻击提示仍在左上角；存档提示移到左下角，避开游戏计时器。冷却中按 `Ctrl+S` 会短暂显示剩余秒数。
- 回档只移动自己的角色一次，并在接下来的几帧核对位置。已到达后小幅偏离显示 `Returned nearby`；发生明显偏离时仍提示回档未保持。
- **`F6` 好友传送**：自己按原来方式开仅好友房，等 Attack 私房状态就绪，进图后按 `F6`，再按左下角名单对应的数字键。只列在当前房间、当前地图上的 Steam 好友；再次按 `F6` 可关闭。好友旁边没有安全落点时不移动。此功能另有 3 秒冷却，不占用存档点。
- **按 F6 没有名单**：v1.2.1 从房主的 Steam 玩家连接定位同图角色，不再依赖场景中的大厅玩家对象。左下角和 `MelonLoader/Latest.log` 会区分不是房主、有人未启用私房模组、房间只有你、好友还没进图等情况。好友仍须使用已兼容的 Attack 私房模组；`F6` 只在房主端操作。

## 安装

1. 安装 [MelonLoader 0.7.3 x64](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3)。
2. 从本仓库的 [Releases](../../releases) 下载合集 ZIP。退出游戏后，把 ZIP 中 `Mods/` 的两个 DLL 放进游戏目录的 `Mods`，替换同名旧版；不要保留重复 DLL。
3. 存档功能不需要额外启动参数。攻击 Mod 继续使用 `--climber-attack-private`，只在满足原有启用条件的仅好友房间生效；详见 [攻击 Mod 说明](attack/README.md)。

## 构建与测试

```pwsh
dotnet build src/AnimalTransferMod.csproj -c Release
dotnet run --project tests/Checkpoint.Tests.csproj -c Release
./pack.ps1
```

测试覆盖每局首存、300 秒边界、换角色不刷新冷却、冷却期间回档和提示位置。打包脚本会核对攻击 DLL 哈希；不附带游戏文件或加载器。
