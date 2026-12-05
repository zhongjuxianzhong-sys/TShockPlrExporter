# TShockPlrExporter

[English](README.md) | **简体中文**

一个帮 TShock 服务器在后台安全导入、导出 Terraria 人物存档（`.plr` 文件）的插件，不卡服、不怕覆盖丢档。

## 这个插件能干什么？

当 TShock 服务器开启**服务器端人物存档（SSC）**后，玩家角色存在服务器数据库里，而不是玩家自己电脑上。**TShockPlrExporter** 可以帮你把两边打通：

- **把角色导出成 `.plr`（服务器 → 本地文件）：** 导出单个玩家或全服所有人的角色，方便玩家带回单人模式继续玩，或者迁移到新服务器。
- **把 `.plr` 导进服务器（本地文件 → 服务器）：** 把一份标准 `.plr` 角色存档写进指定玩家的服务器账号里。
- **默认带保护机制：** 全程后台运行不卡主线程；覆盖旧角色前会自动备份；损坏的 `.plr` 文件会提前拦截；导入时自动处理在线玩家；自动识别 **SQLite、MySQL 和 PostgreSQL** 三种数据库。

## 适用版本与环境

| 项目 | 版本 / 要求 |
| --- | --- |
| 插件版本 | `1.4.1` |
| TShock | `6.2.1` *（使用 PostgreSQL 需要 TShock `6.2` 及以上）* |
| Terraria | `1.4.5.8` |
| 运行环境 | `.NET 9.0` |
| 服务器模式 | 已开启服务器端人物存档（SSC） |
| 数据库后端 | SQLite、MySQL 或 PostgreSQL *（按 `tshock/config.json` 自动识别）* |

## 快速安装

1. **下载插件**
   前往 [GitHub Releases](https://github.com/zhongjuxianzhong-sys/TShockPlrExporter/releases) 下载 `TShockPlrExporter.dll`（也可以[自行编译](#自行编译)）。
   > 只需要这一个 `TShockPlrExporter.dll` 文件。**不要**把 TShock、Terraria 或数据库相关的其他 DLL 复制进 `ServerPlugins`。

2. **放进插件目录**
   把 `TShockPlrExporter.dll` 复制到 TShock 服务器的 `ServerPlugins` 文件夹里。

3. **重启服务器**
   启动或重启 TShock。控制台打印出 `[TShockPlrExporter] v1.4.1 已就绪...` 就说明装好了，插件也会自动在 `tshock/` 下建好 3 个存档文件夹。

4. **给管理员加权限（仅游戏内执行时需要）**
   在**服务器控制台**里直接就能用所有命令。如果想在游戏内聊天框执行，给管理员组加上权限即可（以 `superadmin` 组为例）：
   ```text
   /group addperm superadmin plrexporter.export
   /group addperm superadmin plrexporter.import
   ```
   *（如果你的管理员组不是 `superadmin`，换成你自己的组名就行。）*

## 一步步怎么用

### 导出玩家角色（服务器 → `.plr` 文件）

1. 在服务器控制台或游戏内输入下面任意一条命令：
   ```text
   /player Alice      # 按账号名导出
   /player 12         # 按账号 ID 导出
   /player all        # 一次性导出全部有 SSC 数据的玩家
   ```
2. 命令会立刻回复「导出任务已开始」，等导出完成后再发一条汇总结果（批量导出不会逐个刷屏把人刷掉线）。
3. 打开 `tshock/PlayerExports/` 就能拿到导出的 `.plr` 文件，命名格式为 `{账号名}-{账号ID}.plr`（例如 `Alice-12.plr`）。
4. **想拿到单人模式玩？** 把这个 `.plr` 文件复制到你电脑的 Terraria 角色目录即可（Windows 一般在 `文档\My Games\Terraria\Players`）。

> **玩家在线也能导吗？** 可以。导出在线玩家时，插件会直接抓取他当前角色的实时快照来导出，不会额外改写数据库；离线玩家则导出数据库里最后一次保存的数据。

### 导入玩家角色（`.plr` 文件 → 服务器）

1. 确认目标玩家**已经在服务器上注册过账号**。导入只更新已有账号，不会自动建新账号。
2. 把要导入的 `.plr` 文件直接放进 `tshock/PlayerImports/`（例如 `tshock/PlayerImports/Alice.plr`）。
3. 执行 `/playerimport`，写上账号名（或账号 ID）和**纯文件名**（不要带文件夹路径）：
   ```text
   /playerimport Alice Alice.plr
   /playerimport 12 Alice.plr
   ```
4. 等完成提示出现即可。导入过程中插件会自动帮你做三层保护：
   - **先验文件再动手：** 损坏、截断或更高版本的 `.plr` 文件会被直接拦截，不会误踢人、也不会动旧存档。
   - **自动处理在线玩家：** 如果目标玩家正开着游戏在线，插件会先把他踢下线，并在导入期间暂时禁止他重连（包括 UUID 自动登录），防止旧会话把刚导进去的新角色盖掉。
   - **覆盖前先备份：** 如果这个账号原本就有角色数据，会先自动备份一份到 `tshock/PlayerSscBackups/` 再覆盖。
5. 看到导入完成提示后，让玩家重新登录就能玩新角色了。
6. 放在 `tshock/PlayerImports/` 里的原始文件会原样保留，插件不会自动删掉或移走它。

## 命令与权限速查

| 命令 | 兼容别名 | 所需权限 | 作用 | 示例 |
| --- | --- | --- | --- | --- |
| `/player <账号名\|账号ID\|all>` | `/exportplr` | `plrexporter.export` | 导出单个或全部玩家的 SSC 角色为 `.plr` | `/player Alice` |
| `/playerimport <账号名\|账号ID> <文件名>` | `/importplr` | `plrexporter.import` | 从 `tshock/PlayerImports` 导入 `.plr` 覆盖目标账号 | `/playerimport Alice Alice.plr` |

> **纯数字账号名提示：** 如果你输入的目标是纯数字（比如 `12`），插件会先按**账号 ID** 查找；查不到时会自动改按**账号名**查找，所以纯数字用户名也能正常使用。

## 文件夹说明与自动备份

插件加载时会自动在 `tshock/` 下创建以下 3 个目录（如果不存在，也可以手动创建）：

| 文件夹 | 作用 |
| --- | --- |
| `tshock/PlayerExports` | 存放导出的 `.plr` 文件。 |
| `tshock/PlayerImports` | 导入前把 `.plr` 文件放这里；导入完成后原文件不会被自动删除。 |
| `tshock/PlayerSscBackups` | 导入覆盖前，自动存放目标账号旧角色的备份 `.plr`。 |

- **防覆盖命名：** 导出的文件名统一为 `{账号名}-{账号ID}.plr`。账号名里的特殊符号会替换成 `_`，带上账号 ID 后，像 `a/b` 和 `a_b` 这样相似的名字也不会互相覆盖。
- **自动轮转备份：** 在 `PlayerExports` 和 `PlayerSscBackups` 里，如果同名文件已存在，旧文件会先改名为带毫秒时间戳的 `.plr.bak` 备份；每个账号最多保留最新的 **10 份** `.plr.bak`（加上当前最新的 1 份 `.plr`），更老的备份会自动清理。
- **写出校验：** 导出写完后会检查文件是否存在且非空，避免误报成功。
- **面板服怎么找实际目录：** 游戏内汇总统一显示相对路径 `tshock/PlayerExports`；如果你用面板服需要确认完整绝对路径，在 TShock 日志里搜索 `[TShockPlrExporter]` 就能看到。

## 会导出哪些角色内容？

插件会尽量导出 TShock `6.2.1` 在 SSC 中保存的全部角色数据：

- 生命、最大生命、魔力、最大魔力
- 背包、钱币、弹药、装备、饰品和染料
- 随身储物：猪猪储蓄罐、保险箱、护卫熔炉、虚空袋
- 垃圾槽
- 全部 3 套配装（Loadout）
- 外观与声音：发型、发色、染发剂、肤色、瞳色、服装配色、皮肤款式、声音参数
- 饰品隐藏开关状态
- 渔夫任务完成次数
- TShock 记录的永久增益与解锁状态（如工匠面包、神盾水晶/水果、奥术水晶、银河珍珠、粘性蠕虫、珍馐、生物群系火把、矿车升级包等）
- PVE / PVP 死亡次数

## 使用前要知道的限制与建议

- **只导 SSC 里存过的数据：** 某些只存在玩家本地、TShock 从未保存过的客户端状态无法凭空还原。
- **导入不会新建账号：** 目标玩家必须已经在 TShock 里注册过账号。
- **不动账号其他信息：** 密码、权限组、UUID、领地等服务器数据完全不会被修改。
- **导入只认文件名：** 只能读取直接放在 `tshock/PlayerImports` 里的 `.plr` 文件，不支持子目录、绝对路径、`..` 或网页上传。
- **一次只跑一个任务：** 导出和导入共用队列，同一时间只能执行一个任务，等上一条出结果再跑下一条。
- **大批量操作前请备份整个 `tshock` 目录：** `PlayerSscBackups` 里存的是转换后的 `.plr` 备份，不是数据库原始快照；需要精确回滚时，还是要靠 `tshock` 目录（特别是数据库文件）的完整备份。
- **长期留档请自己另存：** 每个账号只保留最近 10 份 `.plr.bak`，想长期保存请定期拷走归档。
- **PostgreSQL 版本要求：** PostgreSQL 后端需要 TShock `6.2` 及以上版本。

## 常见问题（FAQ）

### 只看到「导出任务已开始」，后面一直没出完成提示？

控制台结果会直接写入控制台和日志文件，一般都会出来。如果一直没等到结果，按下面三步排查：

1. **确认加载的是新版插件：** 看服务器启动日志里有没有 `[TShockPlrExporter] v1.4.1 已就绪`。看不到版本号，说明 `ServerPlugins` 里还是旧 DLL。
2. **去 TShock 日志搜 `[TShockPlrExporter]`：** 成功、失败和报错详情都会无条件写进日志。
3. **再敲一次 `/player` 或 `/playerimport`：** 如果提示「已有玩家存档任务正在执行（已运行 N 秒）」，说明上一个任务还在跑或卡住了。数据库查询超时时间是 30 秒，超过这么久还没结束可以把日志发出来排查。

### 提示导出成功了，但我找不到文件？

默认在 `tshock/PlayerExports/` 下。很多面板服的实际运行目录和你当前打开的目录不是同一个，直接在 TShock 日志里搜索 `[TShockPlrExporter]`，导出完成那条日志里带有完整绝对路径。

### 提示「未找到匹配的账号」？

请确认玩家已经注册了账号，而且（如果是导出）这个账号已经有过 SSC 角色数据。如果用户名带特殊字符或空格，可以直接改用账号 ID：

```text
/player 12
```

### 提示「已有玩家存档任务正在执行」？

同一时间只允许跑一个导入或导出任务，等上一条任务的汇总提示出来后再试。

### 导出或导入失败，提示看「编号 xxxxxxxx」？

为了不把服务器路径和内部报错泄露给游戏内玩家，聊天提示只显示 8 位短编号（例如 `编号 3f2a1b9c`）。在 TShock 日志里直接搜这个编号就能看到完整报错原因。

### 批量导出（`/player all`）有一部分账号失败了？

插件会跳过出错的账号，把其他账号正常导完，并在汇总里告诉你失败总数和前 5 个失败账号。去 TShock 日志里搜索 `[TShockPlrExporter]` 或本次的 8 位编号即可查看具体原因。

### 导入时提示找不到文件？

检查两件事：
1. `.plr` 文件是不是直接放在 `tshock/PlayerImports/` 目录下。
2. 命令参数是不是只写了**文件名**，比如 `/playerimport Alice Alice.plr`；不要写成 `PlayerImports/Alice.plr`、绝对路径或带 `..`。

### 导入时把玩家踢下线了，正常吗？

正常，这是保护机制。玩家在线时旧会话可能会把刚导进去的新角色盖回旧数据，所以插件会先把目标踢下线并暂停重连，写完数据库之后玩家重新登录就能直接用新角色。

### 导入失败了，玩家原来的角色还在吗？

在的。只要目标账号原本有 SSC 数据，覆盖前都会先备份一份到 `tshock/PlayerSscBackups/`。如果导入在写入提交前失败或被取消，原数据库完全不会被改动。想要手动回滚旧角色，只要把备份 `.plr` 复制回 `tshock/PlayerImports/` 再执行 `/playerimport` 即可。

## 自行编译与开发者文档

### 自行编译

需要安装 [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)，在仓库根目录运行：

```powershell
dotnet restore TShockPlrExporter.csproj
dotnet build TShockPlrExporter.csproj -c Release --no-restore --nologo
dotnet test tests/TShockPlrExporter.Tests/TShockPlrExporter.Tests.csproj -c Release --nologo
```

编译输出位于 `bin/Release/net9.0/TShockPlrExporter.dll`；GitHub Actions 也会自动上传同名产物 `TShockPlrExporter-Release`。

### 维护者与工程文档

如果你想了解内部架构、排障手册或参与贡献：

- [`docs/README.md`](docs/README.md) — 工程文档索引与运行手册路由
- [`docs/architecture.md`](docs/architecture.md) — 组件边界、数据流与并发不变量
- [`docs/runbooks/`](docs/runbooks/) — 场景排障手册（SSC、在线玩家、数据库后端、备份恢复、主线程调度）
- [`docs/decisions/`](docs/decisions/) — 架构决策记录（ADR）
- [`CONTRIBUTING.md`](CONTRIBUTING.md) · [`SECURITY.md`](SECURITY.md) · [`LICENSE`](LICENSE)
