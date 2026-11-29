# Animal Checkpoint Mod

《Climber Animals: Together》的个人存档点版，基于 [AnimalTransferMod](https://github.com/crosakabc/climber-animal)（MIT）。保留自己的位置回档，移除原版传送菜单、玩家间传送和手输坐标传送。

- `Ctrl+S`：在当前自己的角色位置放置存档点。每人同时只有一个，下一次成功放置会覆盖旧点。两次成功放置至少间隔 **5 分钟**；冷却中按键不会覆盖旧点。
- `Ctrl+Z`：回到自己的存档点，可以重复用，不消耗存档点，也不重置冷却。
- 存档点限于本轮自己的角色；换关、换角色或重启会清除坐标，但不会重置放置冷却。游戏正常识别 Steam 账号时，冷却按账号分别记录在本机；离线识别不到账号时使用本地配置。
- 联机时各玩家分别安装、各管各的存档点。该限制在客户端生效，不是房主或服务器强制规则，回档仍受游戏本身的联机同步约束。

## 安装

1. 安装 [MelonLoader 0.7.2](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.2)。
2. 从本仓库的 [Releases](../../releases) 下载 `AnimalTransferMod.dll`，放入游戏目录的 `Mods` 文件夹；如果装过原版，先把旧 DLL 移到文件夹外，不要同时加载两版。
3. 进关后使用以上快捷键。操作反馈显示在 MelonLoader 日志里；本版没有 F4 菜单。

## 构建与测试

```pwsh
dotnet build src/AnimalTransferMod.csproj -c Release
dotnet run --project tests/Checkpoint.Tests.csproj -c Release
```

测试覆盖存档点覆盖规则、300 秒边界、冷却期间回档、两个玩家互不影响，以及重启后冷却仍然有效。
