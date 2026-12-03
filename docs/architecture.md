# 架构

本文描述 TShockPlrExporter 的组件边界、主要数据流和维护时必须保持的不变量。用户使用方法见根目录 [`README.md`](../README.md)，具体故障操作见 [`runbooks/`](runbooks/)。

## 运行环境

- TShock `6.2.1`
- Terraria `1.4.5.8`
- .NET `9.0`
- TShock 后端：SQLite、MySQL 或 PostgreSQL

插件通过 TShock 反射加载 `TShockPlrExporter.Plugin`。除 `Plugin` 外，其余类型均为 `internal`，并通过 `InternalsVisibleTo` 提供给单元测试项目。

## 组件边界

| 组件 | 职责 | 不应承担 |
| --- | --- | --- |
| `Plugin.cs` | 注册命令和权限、维护插件生命周期、限制并发任务、编排导入导出、汇总结果 | 直接实现数据库字段映射和 `.plr` 文件编解码 |
| `Data/CharacterDatabase.cs` | 解析 SQLite/MySQL/PostgreSQL 配置、查询账号、读取 `tsCharacter`、事务写入 SSC | 依赖 TShock 的共享 ADO.NET 连接 |
| `Data/CharacterRecord.cs`、`Data/ExportAccount.cs` | 数据库行与账号的内存表示 | 处理进程级并发和文件系统操作 |
| `Exporting/PlrExporter.cs` | 把 SSC 记录还原为 `Player`、安全命名、写 `.plr`、导出备份与轮转 | 决定命令权限或向玩家发送消息 |
| `Exporting/MainThreadQueue.cs` | 把必须访问 Terraria/TShock 主线程状态的工作排队执行 | 执行批量数据库查询或长时间阻塞工作 |
| `Importing/PlrImporter.cs` | 校验导入路径、读取 `.plr`、规范化危险字段、构建 `PlayerData` 并写回 SSC | 查询并踢出在线玩家 |
| `OperationCoordinator.cs`、`OperationLifetime.cs` | 跨实例任务租约、账号导入保护、后台任务关闭与取消 | 在主线程阻塞等待后台任务 |
| `tests/` | 覆盖纯逻辑、路径边界、数据编解码和主线程队列 | 代替真实 TShock 服务器上的端到端验收 |

## 数据流

### 导出

```text
/player
  -> Plugin 在后台线程启动任务
  -> CharacterDatabase 读取 Users 与 tsCharacter
  -> 在主线程采集在线目标玩家的独立 SSC 快照
  -> PlrExporter 构建 Terraria.Player
  -> 备份同名 .plr 并写出新文件
  -> 校验文件存在且非空
  -> Plugin 汇总结果并写日志
```

导出在后台线程执行，避免批量查询、玩家构造和文件写盘阻塞 TShock 主循环。在线快照通过 `PlayerData.CopyCharacter` 采集，在主线程复制其共享的 `hideVisuals` 数组，并改用 `sscDeathsPVE/PVP` 服务器死亡计数。后台转换快照直接写 `.plr`，不延迟回写 SSC，以免覆盖 TShock 稍后保存的新状态。离线、忽略 SSC 或未完成进服的账号使用数据库已有数据。写盘使用 Terraria 内部保存入口；只有内部入口不可用时，才在主线程短临界区内临时关闭 `Main.ServerSideCharacter`，并在 `finally` 中恢复。

### 导入

```text
/playerimport
  -> Plugin 在后台线程启动任务
  -> ResolveInputPath 校验 PlayerImports 下的普通 .plr 文件名
  -> PlrImporter 确认 loadStatus == StatusID.Ok 和完整 Loadout 后规范化字段
  -> 建立账号登录保护租约
  -> 确保目标账号离线
  -> 若已有 SSC，先导出导入前备份
  -> CharacterDatabase 在事务中 upsert tsCharacter
  -> Plugin 汇总结果并写日志，释放登录保护租约
```

导入只在确认文件原生加载成功且目标账号离线后才覆盖 SSC。非空默认失败角色也会被拒绝。登录保护涵盖普通 `PlayerPreLogin` 和优先于 TShock 的 `ContinueConnecting2` 封包拦截（UUID 自动登录绕过前者）；离线判断包括已认证但尚未 spawn 的连接，检查回到主线程形成同步登录屏障。保护覆盖备份、复查和事务提交，所有退出路径通过租约释放。备份失败、离线超时、复查重新上线或提交前收到卸载取消时不继续写入。第三方绕过标准钩子直接赋账号的登录实现不在此保证范围内。

## 数据模型与兼容性

TShock SSC 数据主要位于：

- `Users`：账号 ID 与用户名。
- `tsCharacter`：生命、魔力、外观、库存、Loadout、进度和死亡次数等角色数据。

数据库读取按列名查找，而不是依赖固定列序号。新版本缺少旧字段时使用默认值，并只记录一次缺列警告。SQL 必须同时兼容 SQLite、MySQL 与 PostgreSQL，所有用户输入通过参数传入。

PostgreSQL 的表名由 TShock 以双引号创建（`"Users"`、`"tsCharacter"`），未加引号的同名标识符会被折叠成小写而找不到表，因此表名必须按后端引用（见 `CharacterDatabase.QuoteIdentifier`）。列名相反：TShock 建表时列名未加引号，双方都折叠为小写后匹配，读取侧仍按忽略大小写的列名字典解码。

读取连接从 TShock 配置单独创建。SQLite 读取使用只读模式；MySQL 与 PostgreSQL 使用单独连接。不要把 `TShock.DB` 的共享连接传给后台任务。

## 并发模型

1. 命令入口只做参数校验、任务互斥和后台调度，不在命令线程执行重活。
2. 导出和导入共享静态任务租约，同一时间只允许一个玩家存档任务；旧实例收尾期间新实例不能开始任务。
3. 后台任务通过 `MainThreadQueue` 执行必须回到 Terraria/TShock 主线程的动作：
   - 向在线玩家发送网络消息。
   - 采集在线玩家独立 SSC 快照及检查已认证连接。
   - 导入前踢出在线玩家。
   - 导出回退方案中临时切换 `Main.ServerSideCharacter`。
4. `MainThreadQueue.Invoke` 会阻塞等待主线程抽取队列，只能从后台线程调用。
5. TShock 控制台输出可直接写日志，不应为了控制台结果依赖主线程队列。
6. 队列的入队、关闭、领取和取消通过同一锁协调；15 秒超时和关闭只能撤回未开始项，已开始项必须等完成，不能提前释放任务互斥。
7. 卸载拒绝新任务、取消后台工作、关闭队列；不在主线程阻塞等待。取消源和登录钩子延迟到旧任务结束才释放。事务在提交前检查取消并回滚；已开始的同步提交或保存允许安全收尾，不保证强停。

## 必须保持的不变量

- 导出不能长时间改写 `Main.ServerSideCharacter`，也不能把回退值与失败路径留成全局状态。
- 导出在线玩家前必须先尝试采集独立当前 SSC 快照，不为导出延迟改写数据库。
- 导入必须先确认原生加载状态成功；目标账号离线且登录保护覆盖备份和写入，避免旧会话覆盖导入结果。
- 覆盖已有 SSC 前必须先成功导出备份。
- 导入参数只能是 `PlayerImports` 目录下的 `.plr` 文件名，拒绝绝对路径、子目录和路径穿越。
- 导出路径必须经过文件名清洗并限制在目标目录内。
- 用户可见异常只包含短 trace ID，不包含数据库密码、连接字符串、完整内部异常或服务器绝对路径。
- 插件输出只发布 `TShockPlrExporter.dll`，TShock/Terraria/SQLite/MySQL 运行库由服务器提供。

## 变更检查清单

修改数据库字段或后端行为时：

- 更新 `Data/CharacterDatabase.cs` 和对应测试。
- 更新 [`runbooks/database-backends.md`](runbooks/database-backends.md)。
- 若影响 SSC 字段范围，更新根 README 的用户可见限制。

修改导入导出流程时：

- 检查 [`runbooks/ssc-operations.md`](runbooks/ssc-operations.md)、[`runbooks/online-players.md`](runbooks/online-players.md) 和 [`runbooks/backup-recovery.md`](runbooks/backup-recovery.md)。
- 保持路径、备份、离线和事务边界，并补充回归测试。

修改线程模型时：

- 检查 [`runbooks/main-thread-scheduling.md`](runbooks/main-thread-scheduling.md)。
- 说明新的阻塞点、超时策略和关闭/卸载行为。

调整关键取舍时：

- 在 [`decisions/`](decisions/) 新增 ADR，并链接到受影响文档。

维护后的并发与快照取舍见 [ADR 0006](decisions/0006-safe-operation-lifecycle-and-snapshots.md)。
