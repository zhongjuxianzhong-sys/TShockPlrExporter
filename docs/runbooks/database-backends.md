# SQLite/MySQL/PostgreSQL Runbook

## 适用范围

用于诊断 TShock 后端的识别、连接、读取兼容性、写入失败和超时问题。

## 前置条件

- 服务器已至少启动过一次，目标后端中已存在 TShock 创建的 `Users` 与 `tsCharacter` 表。
- 已确认 `tshock/config.json` 的 `StorageType` 与实际数据库一致。
- 排查前先备份数据库；不要把含密码的连接字符串写进聊天、工单或日志。

## 后端选择

插件读取 `tshock/config.json`：

- `StorageType` 为 `sqlite` 或空值时使用 SQLite。
- `StorageType` 为 `mysql` 时使用 MySQL。
- `StorageType` 为 `postgres` 时使用 PostgreSQL（需要 TShock 6.2 及以上版本）。
- 其他非空值会提示不支持，插件目前只支持 SQLite、MySQL 与 PostgreSQL。

读取 `tsCharacter` 使用独立连接；SQLite 读取连接为只读模式。导入写回使用独立读写连接和事务。

## SQLite 检查

1. 确认服务器已启动并生成 `tshock/tshock.sqlite`，或确认配置指向自定义路径。
2. 检查 `SqliteConnectionString` 或 `SqliteDBPath` 是否相对 `TShock.SavePath` 正确解析。
3. 确认运行 TShock 的账号对数据库文件具有读取权限；导入还需要写入权限和目录权限。
4. 确认数据库没有被独占锁定或被其他工具以不兼容方式打开。

常见结果：

| 日志或现象 | 含义 | 处理 |
| --- | --- | --- |
| 未找到 TShock 的 SQLite 数据库 | 配置路径不存在 | 修正路径，或启动服务器生成数据库 |
| `SQLite Error 8` / read-only | 文件或目录权限不足、只读介质或锁冲突 | 停止写入，修复权限和磁盘状态后重试 |
| 查询超过 30 秒 | 数据库被锁、磁盘异常或服务器资源耗尽 | 检查锁持有者、磁盘 I/O 和服务器负载 |

## MySQL 检查

1. 优先检查 `MySqlConnectionString`；为空时插件会从分散的 `MySql*` 配置构造连接字符串。
2. 确认 `MySqlHost`、端口、数据库名、用户名和密码正确。
3. 确认 TShock 本身可以正常读写同一数据库。
4. 不要在聊天、工单或日志中粘贴连接字符串，因为它可能包含数据库密码。

常见结果：

| 日志或现象 | 含义 | 处理 |
| --- | --- | --- |
| `MySqlHost 为空` | StorageType 为 MySQL，但没有可用主机配置 | 补齐连接字符串或 MySQL 主机配置 |
| 连接超时 | 网络、DNS、防火墙或数据库负载问题 | 先用最小客户端验证连通性，再检查数据库负载 |
| 写入影响 0 行 | 目标账号状态或事务结果异常 | 不要重复盲写；检查 `Users`、`tsCharacter` 和事务日志 |

## PostgreSQL 检查

1. 优先检查 `PostgresConnectionString`；为空时插件会从 `PostgresHost`（可带端口，默认 `5432`）、`PostgresDbName`、`PostgresUsername`、`PostgresPassword` 构造连接字符串。
2. 确认 `PostgresHost` 非空；为空时插件会明确报「PostgresHost 为空」而不是抛出底层连接异常。
3. 确认 TShock 本身可以正常读写同一数据库。PostgreSQL 后端需要 TShock 6.2 及以上版本。
4. 表名区分大小写：TShock 用双引号建表（`"Users"`、`"tsCharacter"`）。手工核对时必须带上引号，未加引号的 `select * from tsCharacter` 会被折叠成小写并报表不存在，这不代表插件有问题。
5. 不要在聊天、工单或日志中粘贴连接字符串，因为它可能包含数据库密码。

常见结果：

| 日志或现象 | 含义 | 处理 |
| --- | --- | --- |
| `PostgresHost 为空` | StorageType 为 postgres，但没有可用主机配置 | 补齐连接字符串或 Postgres 主机配置 |
| 连接失败 / 认证失败 | 主机、端口、库名、账号或 `pg_hba.conf` 限制 | 先用最小客户端验证连通性，再检查数据库侧配置 |
| `relation "tscharacter" does not exist` | 查询方漏写引号，或表不是 TShock 创建的同名表 | 用带引号的表名核对；确认 TShock 已初始化数据库 |
| 写入影响 0 行 | 目标账号状态或事务结果异常 | 不要重复盲写；检查 `Users`、`tsCharacter` 和事务日志 |

验证方式：

```sql
-- 用最小客户端（psql 等）确认表存在且大小写正确
SELECT count(*) FROM "Users";
SELECT count(*) FROM "tsCharacter";
```

失败后的下一步：先确认 TShock 自身在 postgres 后端下能正常保存角色（登录、退出一次再查询 `tsCharacter`），再重试插件的导出/导入；仍然失败时保留插件日志编号对应的完整异常。

## 列兼容性

`tsCharacter` 的列可能随 TShock 版本增减。插件按列名读取，缺少预期列时使用默认值，并且每个服务器生命周期只提示一次缺列警告。

如果出现大量字段默认值，检查 TShock 版本和数据库迁移是否完整。不要通过调整列顺序或手工重建表绕过兼容检查。

## 安全要求

- 所有查询都使用参数；不要为排障临时拼接 SQL。
- 不要把数据库密码写入 AGENTS、runbook 或 issue。
- 大范围修复前先备份数据库。
- 若怀疑写入失败或事务未完成，先停止服务器并保留日志，再决定恢复步骤。

## 取消与依赖维护

- SSC 写入使用独立连接事务，执行后、提交前检查卸载取消；收到取消或异常时回滚。已开始的同步提交不能安全强停，应以日志和最终数据库状态为准。
- 在线导出使用内存快照，不再为导出同步写库；不要为加速导出把旧快照延迟写回 SSC。
- 定期运行 `dotnet list TShockPlrExporter.csproj package --vulnerable --include-transitive`，同时核对实际 TShock 运行库。当前传递依赖告警包括 SQLitePCLRaw.lib.e_sqlite3 2.1.10 和 System.Text.Json 8.0.4；编译依赖不随插件部署，单独改引用不能证明服务器风险消除。
- .NET 9 已于 2026-11-10 结束官方支持，迁移需先确认 TShock/OTAPI 兼容；不要单独改变目标框架或复制数据库运行库。参见 [.NET 支持政策](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)、[SQLite 公告](https://github.com/advisories/GHSA-2m69-gcr7-jv3q)、[JSON 公告](https://github.com/advisories/GHSA-8g4q-xg66-9fp4)。
