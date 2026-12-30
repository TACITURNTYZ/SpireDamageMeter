# Spire Damage Meter — Steam 创意工坊发布说明

## 已整理好的上传包（对齐官方 `megacrit/sts2-mod-uploader`）
目录：`E:\STS2Mods\SpireDamageMeter\workshop\`
- `content/SpireDamageMeter.dll`（已去重日志、0 警告 0 错误 Release 编译）
- `content/SpireDamageMeter.json`（`has_dll: true`、`has_pck: false`、`affects_gameplay: false`、`min_game_version: "0.111.1"`）
- `image.png`（1280×720 封面图，约 138 KB，远小于 Steam 1 MB 限制）
- `workshop.json`（标题、可见性、标签、更新说明）
- `description.txt`（完整中英文 BBCode 介绍，自动覆盖长简介）

## 发布步骤
1. 前往官方仓库下载 `ModUploader.exe`：
   https://github.com/megacrit/sts2-mod-uploader/releases
2. 确保本地 **Steam 客户端已登录** 且同意过 Steam 创意工坊协议。
3. 在 PowerShell 执行上传命令：
   ```powershell
   .\ModUploader.exe upload -w "E:\STS2Mods\SpireDamageMeter\workshop"
   ```
4. 查询官方安全审核状态：
   ```powershell
   .\ModUploader.exe status -w "E:\STS2Mods\SpireDamageMeter\workshop"
   ```
5. 审核通过后即可在 Steam 创意工坊公开订阅（提示：若你同时在本地 `mods\` 目录保留了同版本副本，游戏会优先加载本地副本并自动禁用工坊重复项，方便你后续继续开发调试）。
6. 以后每次修改代码，运行根目录的 `build_and_install.ps1` 会自动更新 `workshop\content\`，修改 `workshop.json` 的 `changeNote` 后再次执行 `upload` 即可更新工坊版本。
