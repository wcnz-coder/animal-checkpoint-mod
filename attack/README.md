# Climber Attack

《Climber Animals: Together》的 Windows Steam 版私房 Mod。支持单人练习和 Steam 邀请多人：

- 画面左上角显示攻击冷却倒计时；可再次攻击时显示 `Attack: READY`。
- 原版 2.0 秒冷却改为 **1.0 秒**（缩短 50%）。不改变攻速动画、输入键和判定中心。
- 原版球形命中判定的**半径增加 20%**。每次攻击只缩放一次，不改变击退强度。

## 安装和联机

1. 每位玩家安装 [MelonLoader 0.7.3 x64](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3) 至游戏目录，再把本仓库的 `Mods/ClimberAttack.dll` 放进游戏的 `Mods` 文件夹。首次启动 MelonLoader 可能需要下载 .NET 6 运行时和生成 IL2CPP 组件。
2. 每位玩家在 Steam → 游戏属性 → 启动选项添加 `--climber-attack-private`。
3. 房主新建房间时勾选**仅好友**。看到 `Private mod lobby ready for Steam invitations.` 日志后，用 Steam 邀请队友；模组房不在公开列表。
4. 同版本玩家到齐后倒计时自动启用。房里有未安装或没启用的玩家时，显示 `Attack mod: waiting for peers`，实际攻击参数保持原版。

从 v0.1.0 升级时，所有参与者都需要换成 v0.1.1 并重启游戏；旧版和新版混用不会启用 Mod 效果。

公开房间和其他未标记的房间不启用。模组不新增攻击指令，不修改 Mirror 的 Command/RPC 数据，也不替换游戏文件。模组的协议标记只走 [Steam 房间元数据](https://partner.steamgames.com/doc/api/ISteamMatchmaking)，不需要额外服务器。

## 兼容性与排查

- 目标为 Windows Steam Build `25938989`。有更新时会核对两个游戏文件的 SHA-256；不匹配则保持原版。仓库不附带任何游戏文件。
- 添加 `--climber-attack-debug` 可在 `MelonLoader/Latest.log` 查看实际提前触发和命中半径的日志。
- 暂停使用：移除启动参数后重启。卸载：关闭游戏，从 `Mods` 删除 `ClimberAttack.dll`；不需要回滚游戏文件。

## 源码构建与检查

使用 .NET SDK（8 或更新）和本机的 MelonLoader 0.7.3：

```powershell
dotnet build src/ClimberAttack.csproj -c Release -p:MelonNet6='D:\SteamLibrary\steamapps\common\Climber Animals Together\MelonLoader\net6'
dotnet run --project tests/Checks.csproj
```

`tests` 可选接收本地游戏程序集目录，用于确认对应符号是否存在。请勿将游戏程序集拷入仓库。
