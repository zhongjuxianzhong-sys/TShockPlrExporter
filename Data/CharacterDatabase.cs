using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Xna.Framework;
using MySql.Data.MySqlClient;
using Npgsql;
using Terraria;
using TShockAPI;

namespace TShockPlrExporter.Data;

/// <summary>TShock 支持的存储后端。</summary>
internal enum StorageBackend
{
    Sqlite,
    MySql,
    Postgres
}

/// <summary>
/// 读取 TShock 的账号表与 SSC 人物表。
/// 有意不复用 <see cref="TShock.DB"/>：ADO.NET 连接不是线程安全的，导出运行在
/// 后台线程，共用那一个连接会与服务器自身的查询相互踩踏。这里按 TShock 的配置
/// 另开一个专用连接，并且只发 SELECT。
/// </summary>
internal sealed class CharacterDatabase : IDisposable
{
    private const string AccountSelectTemplate = "SELECT u.ID, u.Username FROM {0} u";

    private const string SscAccountSelectTemplate =
        AccountSelectTemplate + " INNER JOIN {1} c ON c.Account = u.ID";

    private const string InsertCharacterSqlTemplate =
        "INSERT INTO {0} (Account, Health, MaxHealth, Mana, MaxMana, Inventory, extraSlot, spawnX, spawnY, " +
        "skinVariant, hair, hairDye, hairColor, pantsColor, shirtColor, underShirtColor, shoeColor, hideVisuals, " +
        "skinColor, eyeColor, questsCompleted, usingBiomeTorches, happyFunTorchTime, unlockedBiomeTorches, " +
        "currentLoadoutIndex, ateArtisanBread, usedAegisCrystal, usedAegisFruit, usedArcaneCrystal, usedGalaxyPearl, " +
        "usedGummyWorm, usedAmbrosia, unlockedSuperCart, enabledSuperCart, deathsPVE, deathsPVP, voiceVariant, " +
        "voicePitchOffset, team) VALUES (@account, @health, @maxHealth, @mana, @maxMana, @inventory, @extraSlot, " +
        "@spawnX, @spawnY, @skinVariant, @hair, @hairDye, @hairColor, @pantsColor, @shirtColor, @underShirtColor, " +
        "@shoeColor, @hideVisuals, @skinColor, @eyeColor, @questsCompleted, @usingBiomeTorches, @happyFunTorchTime, " +
        "@unlockedBiomeTorches, @currentLoadoutIndex, @ateArtisanBread, @usedAegisCrystal, @usedAegisFruit, " +
        "@usedArcaneCrystal, @usedGalaxyPearl, @usedGummyWorm, @usedAmbrosia, @unlockedSuperCart, @enabledSuperCart, " +
        "@deathsPVE, @deathsPVP, @voiceVariant, @voicePitchOffset, @team);";

    private const string UpdateCharacterSqlTemplate =
        "UPDATE {0} SET Health = @health, MaxHealth = @maxHealth, Mana = @mana, MaxMana = @maxMana, " +
        "Inventory = @inventory, extraSlot = @extraSlot, spawnX = @spawnX, spawnY = @spawnY, " +
        "skinVariant = @skinVariant, hair = @hair, hairDye = @hairDye, hairColor = @hairColor, " +
        "pantsColor = @pantsColor, shirtColor = @shirtColor, underShirtColor = @underShirtColor, " +
        "shoeColor = @shoeColor, hideVisuals = @hideVisuals, skinColor = @skinColor, eyeColor = @eyeColor, " +
        "questsCompleted = @questsCompleted, usingBiomeTorches = @usingBiomeTorches, " +
        "happyFunTorchTime = @happyFunTorchTime, unlockedBiomeTorches = @unlockedBiomeTorches, " +
        "currentLoadoutIndex = @currentLoadoutIndex, ateArtisanBread = @ateArtisanBread, " +
        "usedAegisCrystal = @usedAegisCrystal, usedAegisFruit = @usedAegisFruit, " +
        "usedArcaneCrystal = @usedArcaneCrystal, usedGalaxyPearl = @usedGalaxyPearl, " +
        "usedGummyWorm = @usedGummyWorm, usedAmbrosia = @usedAmbrosia, " +
        "unlockedSuperCart = @unlockedSuperCart, enabledSuperCart = @enabledSuperCart, deathsPVE = @deathsPVE, " +
        "deathsPVP = @deathsPVP, voiceVariant = @voiceVariant, voicePitchOffset = @voicePitchOffset, " +
        "team = @team WHERE Account = @account;";

    /// <summary>
    /// 单条查询最长等待秒数。导出跑在后台线程，如果数据库无响应而查询又不超时，
    /// 整个任务会永久挂住，并把「同一时间只允许一个导出」的标志一直占着，直到重启服务器。
    /// </summary>
    private const int CommandTimeoutSeconds = 30;

    private static bool schemaWarningLogged;

    private readonly IDbConnection connection;
    private readonly string accountSelect;
    private readonly string sscAccountSelect;
    private readonly string insertCharacterSql;
    private readonly string updateCharacterSql;
    private readonly string characterTable;

    private CharacterDatabase(IDbConnection connection, StorageBackend backend)
    {
        this.connection = connection;

        string usersTable = QuoteIdentifier("Users", backend);
        characterTable = QuoteIdentifier("tsCharacter", backend);

        accountSelect = string.Format(CultureInfo.InvariantCulture, AccountSelectTemplate, usersTable);
        sscAccountSelect = string.Format(
            CultureInfo.InvariantCulture, SscAccountSelectTemplate, usersTable, characterTable);
        insertCharacterSql = string.Format(CultureInfo.InvariantCulture, InsertCharacterSqlTemplate, characterTable);
        updateCharacterSql = string.Format(CultureInfo.InvariantCulture, UpdateCharacterSqlTemplate, characterTable);
    }

    public static CharacterDatabase Open()
    {
        return Open(readOnly: true);
    }

    public static CharacterDatabase OpenForWrite()
    {
        return Open(readOnly: false);
    }

    private static CharacterDatabase Open(bool readOnly)
    {
        string storageType = TShock.Config.Settings.StorageType?.Trim() ?? string.Empty;

        if (storageType.Equals("mysql", StringComparison.OrdinalIgnoreCase))
        {
            return new CharacterDatabase(OpenMySql(), StorageBackend.MySql);
        }

        // TShock 6.2 起支持 postgres；表名在 PostgreSQL 上带双引号创建，必须按后端引用。
        if (storageType.Equals("postgres", StringComparison.OrdinalIgnoreCase))
        {
            return new CharacterDatabase(OpenPostgreSql(), StorageBackend.Postgres);
        }

        if (storageType.Length != 0 && !storageType.Equals("sqlite", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"不支持的存储类型“{storageType}”，插件目前只支持 sqlite、mysql 与 postgres。");
        }

        return new CharacterDatabase(OpenSqlite(readOnly), StorageBackend.Sqlite);
    }

    public void Dispose()
    {
        connection.Dispose();
    }

    private static IDbConnection OpenSqlite(bool readOnly)
    {
        string connectionString = BuildSqliteConnectionString(
            TShock.SavePath,
            TShock.Config.Settings.SqliteConnectionString,
            TShock.Config.Settings.SqliteDBPath,
            readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate);

        SqliteConnection connection = new(connectionString);
        connection.Open();
        return connection;
    }

    internal static string BuildSqliteConnectionString(
        string savePath,
        string? configuredConnectionString,
        string? configuredPath,
        SqliteOpenMode mode = SqliteOpenMode.ReadOnly)
    {
        SqliteConnectionStringBuilder builder;

        if (!string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            builder = new SqliteConnectionStringBuilder(configuredConnectionString);
            builder.DataSource = ResolveSqliteDatabasePath(
                savePath,
                string.IsNullOrWhiteSpace(builder.DataSource) ? configuredPath : builder.DataSource);
        }
        else
        {
            builder = new SqliteConnectionStringBuilder
            {
                DataSource = ResolveSqliteDatabasePath(savePath, configuredPath)
            };
        }

        builder.Mode = mode;
        return builder.ToString();
    }

    internal static string ResolveSqliteDatabasePath(string savePath, string? configuredPath)
    {
        string path = string.IsNullOrWhiteSpace(configuredPath) ? "tshock.sqlite" : configuredPath;
        string fullPath = Path.GetFullPath(
            Path.IsPathRooted(path) ? path : Path.Combine(savePath, path));

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("未找到 TShock 的 SQLite 数据库文件。", fullPath);
        }

        return fullPath;
    }

    private static IDbConnection OpenMySql()
    {
        string connectionString = BuildMySqlConnectionString();

        // 注意：任何异常信息、日志都不要带上 connectionString，里面含有数据库密码。
        MySqlConnection connection = new(connectionString);
        connection.Open();
        return connection;
    }

    private static string BuildMySqlConnectionString()
    {
        string configured = TShock.Config.Settings.MySqlConnectionString ?? string.Empty;

        if (configured.Trim().Length != 0)
        {
            return configured;
        }

        string[] host = (TShock.Config.Settings.MySqlHost ?? string.Empty).Split(':');

        if (host.Length == 0 || host[0].Trim().Length == 0)
        {
            throw new InvalidOperationException("TShock 配置为 MySQL 存储，但 MySqlHost 为空，无法连接数据库。");
        }

        MySqlConnectionStringBuilder builder = new()
        {
            Server = host[0].Trim(),
            Port = host.Length > 1 && uint.TryParse(host[1], out uint port) ? port : 3306u,
            Database = TShock.Config.Settings.MySqlDbName ?? string.Empty,
            UserID = TShock.Config.Settings.MySqlUsername ?? string.Empty,
            Password = TShock.Config.Settings.MySqlPassword ?? string.Empty
        };

        return builder.ToString();
    }

    private static IDbConnection OpenPostgreSql()
    {
        string connectionString = BuildPostgresConnectionString(
            TShock.Config.Settings.PostgresConnectionString,
            TShock.Config.Settings.PostgresHost ?? string.Empty,
            TShock.Config.Settings.PostgresDbName ?? string.Empty,
            TShock.Config.Settings.PostgresUsername ?? string.Empty,
            TShock.Config.Settings.PostgresPassword ?? string.Empty);

        // 注意：任何异常信息、日志都不要带上 connectionString，里面含有数据库密码。
        NpgsqlConnection connection = new(connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>
    /// 按 TShock 的规则构造 PostgreSQL 连接：优先使用完整的 PostgresConnectionString，
    /// 否则由 PostgresHost（可带端口，默认 5432）与库名、账号、密码拼装。
    /// </summary>
    internal static string BuildPostgresConnectionString(
        string? configuredConnectionString,
        string host,
        string database,
        string username,
        string password)
    {
        if (!string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            return new NpgsqlConnectionStringBuilder(configuredConnectionString).ConnectionString;
        }

        string[] hostParts = host.Split(':');

        if (hostParts.Length == 0 || hostParts[0].Trim().Length == 0)
        {
            throw new InvalidOperationException("TShock 配置为 postgres 存储，但 PostgresHost 为空，无法连接数据库。");
        }

        NpgsqlConnectionStringBuilder builder = new()
        {
            Host = hostParts[0].Trim(),
            Port = hostParts.Length > 1 && int.TryParse(hostParts[1], out int port) ? port : 5432,
            Database = database,
            Username = username,
            Password = password
        };

        return builder.ConnectionString;
    }

    /// <summary>
    /// 引用表名。TShock 在 PostgreSQL 上用双引号建表以保留大小写（例如 "tsCharacter"），
    /// 未加引号的同名标识符会被折叠成小写从而找不到表；SQLite 与 MySQL 保持原有写法。
    /// 列名不在此处理：TShock 建表时列名未加引号，双方都会折叠成小写后匹配。
    /// </summary>
    internal static string QuoteIdentifier(string identifier, StorageBackend backend)
    {
        return backend == StorageBackend.Postgres ? $"\"{identifier}\"" : identifier;
    }

    private IDbCommand CreateCommand(string sql, IDbTransaction? transaction = null)
    {
        IDbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = CommandTimeoutSeconds;

        if (transaction is not null)
        {
            command.Transaction = transaction;
        }

        return command;
    }

    private static void AddParameter(IDbCommand command, string name, object? value)
    {
        IDbDataParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    public IReadOnlyList<ExportAccount> GetAllAccounts()
    {
        using IDbCommand command = CreateCommand($"{sscAccountSelect} ORDER BY u.ID;");
        return ReadAccounts(command);
    }

    public IReadOnlyList<ExportAccount> FindAccounts(string target)
    {
        return FindAccounts(target, sscAccountSelect);
    }

    /// <summary>
    /// 导入需要允许覆盖尚未有 tsCharacter 的账号，因此这里只查 Users 表。
    /// </summary>
    public IReadOnlyList<ExportAccount> FindImportAccounts(string target)
    {
        return FindAccounts(target, accountSelect);
    }

    private IReadOnlyList<ExportAccount> FindAccounts(string target, string accountSelect)
    {
        if (int.TryParse(target, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
        {
            using IDbCommand byId = CreateCommand($"{accountSelect} WHERE u.ID = @id;");
            AddParameter(byId, "@id", id);

            IReadOnlyList<ExportAccount> matches = ReadAccounts(byId);
            if (matches.Count != 0)
            {
                return matches;
            }

            // 按 ID 查不到就继续按名字查：否则纯数字的账号名永远查不出来。
        }

        // 用 LOWER() 而不是 COLLATE NOCASE：后者是 SQLite 专有语法，在 MySQL 上会直接报错。
        using IDbCommand byName = CreateCommand($"{accountSelect} WHERE LOWER(u.Username) = LOWER(@name);");
        AddParameter(byName, "@name", target);
        return ReadAccounts(byName);
    }

    public bool CharacterExists(int accountId)
    {
        using IDbCommand command = CreateCommand($"SELECT 1 FROM {characterTable} WHERE Account = @account;");
        AddParameter(command, "@account", accountId);
        return command.ExecuteScalar() is not null;
    }

    /// <summary>
    /// 导入使用独立连接直接 upsert tsCharacter，避免依赖 TShock 的共享数据库连接或游戏主线程。
    /// </summary>
    public void UpsertCharacter(int accountId, PlayerData data, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using IDbTransaction transaction = connection.BeginTransaction();

        try
        {
            bool exists = CharacterExists(accountId, transaction);
            using IDbCommand command = CreateCommand(exists ? updateCharacterSql : insertCharacterSql, transaction);
            AddCharacterParameters(command, accountId, data);

            int affected = command.ExecuteNonQuery();
            if (affected <= 0)
            {
                throw new InvalidOperationException($"tsCharacter 写入未影响任何行：账号 {accountId}。");
            }

            // 同步命令可能已经执行，但取消发生在提交前时必须回滚，不能把关闭当成功。
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        catch
        {
            TryRollback(transaction);
            throw;
        }
    }

    private bool CharacterExists(int accountId, IDbTransaction transaction)
    {
        using IDbCommand command = CreateCommand(
            $"SELECT 1 FROM {characterTable} WHERE Account = @account;", transaction);
        AddParameter(command, "@account", accountId);
        return command.ExecuteScalar() is not null;
    }

    private static void AddCharacterParameters(IDbCommand command, int accountId, PlayerData data)
    {
        AddParameter(command, "@account", accountId);
        AddParameter(command, "@health", data.health);
        AddParameter(command, "@maxHealth", data.maxHealth);
        AddParameter(command, "@mana", data.mana);
        AddParameter(command, "@maxMana", data.maxMana);
        AddParameter(command, "@inventory", string.Join("~", data.inventory));
        AddParameter(command, "@extraSlot", data.extraSlot);
        AddParameter(command, "@spawnX", data.spawnX);
        AddParameter(command, "@spawnY", data.spawnY);
        AddParameter(command, "@skinVariant", data.skinVariant);
        AddParameter(command, "@hair", data.hair);
        AddParameter(command, "@hairDye", data.hairDye);
        AddParameter(command, "@hairColor", TShock.Utils.EncodeColor(data.hairColor));
        AddParameter(command, "@pantsColor", TShock.Utils.EncodeColor(data.pantsColor));
        AddParameter(command, "@shirtColor", TShock.Utils.EncodeColor(data.shirtColor));
        AddParameter(command, "@underShirtColor", TShock.Utils.EncodeColor(data.underShirtColor));
        AddParameter(command, "@shoeColor", TShock.Utils.EncodeColor(data.shoeColor));
        AddParameter(command, "@hideVisuals", TShock.Utils.EncodeBoolArray(data.hideVisuals));
        AddParameter(command, "@skinColor", TShock.Utils.EncodeColor(data.skinColor));
        AddParameter(command, "@eyeColor", TShock.Utils.EncodeColor(data.eyeColor));
        AddParameter(command, "@questsCompleted", data.questsCompleted);
        AddParameter(command, "@usingBiomeTorches", data.usingBiomeTorches);
        AddParameter(command, "@happyFunTorchTime", data.happyFunTorchTime);
        AddParameter(command, "@unlockedBiomeTorches", data.unlockedBiomeTorches);
        AddParameter(command, "@currentLoadoutIndex", data.currentLoadoutIndex);
        AddParameter(command, "@ateArtisanBread", data.ateArtisanBread);
        AddParameter(command, "@usedAegisCrystal", data.usedAegisCrystal);
        AddParameter(command, "@usedAegisFruit", data.usedAegisFruit);
        AddParameter(command, "@usedArcaneCrystal", data.usedArcaneCrystal);
        AddParameter(command, "@usedGalaxyPearl", data.usedGalaxyPearl);
        AddParameter(command, "@usedGummyWorm", data.usedGummyWorm);
        AddParameter(command, "@usedAmbrosia", data.usedAmbrosia);
        AddParameter(command, "@unlockedSuperCart", data.unlockedSuperCart);
        AddParameter(command, "@enabledSuperCart", data.enabledSuperCart);
        AddParameter(command, "@deathsPVE", data.deathsPVE);
        AddParameter(command, "@deathsPVP", data.deathsPVP);
        AddParameter(command, "@voiceVariant", data.voiceVariant);
        AddParameter(command, "@voicePitchOffset", data.voicePitchOffset);
        AddParameter(command, "@team", data.team);
    }

    private static void TryRollback(IDbTransaction transaction)
    {
        try
        {
            transaction.Rollback();
        }
        catch
        {
            // 保留原始异常，回滚失败只作为二次故障忽略。
        }
    }

    private static IReadOnlyList<ExportAccount> ReadAccounts(IDbCommand command)
    {
        List<ExportAccount> accounts = new();

        using IDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            accounts.Add(new ExportAccount(
                Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture),
                Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture) ?? string.Empty));
        }

        return accounts;
    }

    public CharacterRecord? ReadCharacter(int accountId)
    {
        using IDbCommand command = CreateCommand($"SELECT * FROM {characterTable} WHERE Account = @account;");
        AddParameter(command, "@account", accountId);

        using IDataReader reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        // 按列名建索引而不是逐个 GetOrdinal：TShock 版本之间 tsCharacter 的列会增减，
        // 缺列时应该退化成默认值，而不是抛 IndexOutOfRangeException 让整个账号导出失败。
        Dictionary<string, int> columns = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < reader.FieldCount; i++)
        {
            columns[reader.GetName(i)] = i;
        }

        WarnAboutMissingColumns(columns);
        return ReadRecord(reader, columns);
    }

    private static CharacterRecord ReadRecord(IDataReader reader, Dictionary<string, int> columns)
    {
        return new CharacterRecord
        {
            Account = GetInt(reader, columns, "Account"),
            Health = GetInt(reader, columns, "Health"),
            MaxHealth = GetInt(reader, columns, "MaxHealth"),
            Mana = GetInt(reader, columns, "Mana"),
            MaxMana = GetInt(reader, columns, "MaxMana"),
            Inventory = DecodeInventory(GetString(reader, columns, "Inventory")),
            ExtraSlot = GetInt(reader, columns, "extraSlot"),
            SpawnX = GetInt(reader, columns, "spawnX"),
            SpawnY = GetInt(reader, columns, "spawnY"),
            SkinVariant = GetInt(reader, columns, "skinVariant"),
            Hair = GetInt(reader, columns, "hair"),
            HairDye = GetInt(reader, columns, "hairDye"),
            HairColor = DecodeColor(GetNullableInt(reader, columns, "hairColor"), new Color(215, 90, 55)),
            PantsColor = DecodeColor(GetNullableInt(reader, columns, "pantsColor"), new Color(255, 230, 175)),
            ShirtColor = DecodeColor(GetNullableInt(reader, columns, "shirtColor"), new Color(175, 165, 140)),
            UnderShirtColor = DecodeColor(GetNullableInt(reader, columns, "underShirtColor"), new Color(160, 180, 215)),
            ShoeColor = DecodeColor(GetNullableInt(reader, columns, "shoeColor"), new Color(160, 105, 60)),
            HideVisuals = DecodeBoolArray(GetNullableInt(reader, columns, "hideVisuals"), 10),
            SkinColor = DecodeColor(GetNullableInt(reader, columns, "skinColor"), new Color(255, 125, 90)),
            EyeColor = DecodeColor(GetNullableInt(reader, columns, "eyeColor"), new Color(105, 90, 75)),
            QuestsCompleted = GetInt(reader, columns, "questsCompleted"),
            UsingBiomeTorches = GetBool(reader, columns, "usingBiomeTorches"),
            HappyFunTorchTime = GetBool(reader, columns, "happyFunTorchTime"),
            UnlockedBiomeTorches = GetBool(reader, columns, "unlockedBiomeTorches"),
            CurrentLoadoutIndex = GetInt(reader, columns, "currentLoadoutIndex"),
            AteArtisanBread = GetBool(reader, columns, "ateArtisanBread"),
            UsedAegisCrystal = GetBool(reader, columns, "usedAegisCrystal"),
            UsedAegisFruit = GetBool(reader, columns, "usedAegisFruit"),
            UsedArcaneCrystal = GetBool(reader, columns, "usedArcaneCrystal"),
            UsedGalaxyPearl = GetBool(reader, columns, "usedGalaxyPearl"),
            UsedGummyWorm = GetBool(reader, columns, "usedGummyWorm"),
            UsedAmbrosia = GetBool(reader, columns, "usedAmbrosia"),
            UnlockedSuperCart = GetBool(reader, columns, "unlockedSuperCart"),
            EnabledSuperCart = GetBool(reader, columns, "enabledSuperCart"),
            DeathsPve = GetInt(reader, columns, "deathsPVE"),
            DeathsPvp = GetInt(reader, columns, "deathsPVP"),
            VoiceVariant = GetInt(reader, columns, "voiceVariant"),
            VoicePitchOffset = GetFloat(reader, columns, "voicePitchOffset"),
            Team = GetInt(reader, columns, "team")
        };
    }

    /// <summary>把已在主线程采集的独立 SSC 快照转换为导出记录，不触碰在线 Player 或数据库。</summary>
    internal static CharacterRecord FromPlayerData(int accountId, PlayerData data)
    {
        return new CharacterRecord
        {
            Account = accountId,
            Health = data.health,
            MaxHealth = data.maxHealth,
            Mana = data.mana,
            MaxMana = data.maxMana,
            Inventory = DecodeInventory(string.Join("~", data.inventory)),
            ExtraSlot = data.extraSlot ?? 0,
            SpawnX = data.spawnX,
            SpawnY = data.spawnY,
            SkinVariant = data.skinVariant ?? 0,
            Hair = data.hair ?? 0,
            HairDye = data.hairDye,
            HairColor = data.hairColor ?? new Color(215, 90, 55),
            PantsColor = data.pantsColor ?? new Color(255, 230, 175),
            ShirtColor = data.shirtColor ?? new Color(175, 165, 140),
            UnderShirtColor = data.underShirtColor ?? new Color(160, 180, 215),
            ShoeColor = data.shoeColor ?? new Color(160, 105, 60),
            HideVisuals = (bool[])data.hideVisuals.Clone(),
            SkinColor = data.skinColor ?? new Color(255, 125, 90),
            EyeColor = data.eyeColor ?? new Color(105, 90, 75),
            QuestsCompleted = data.questsCompleted,
            UsingBiomeTorches = data.usingBiomeTorches != 0,
            HappyFunTorchTime = data.happyFunTorchTime != 0,
            UnlockedBiomeTorches = data.unlockedBiomeTorches != 0,
            CurrentLoadoutIndex = data.currentLoadoutIndex,
            AteArtisanBread = data.ateArtisanBread != 0,
            UsedAegisCrystal = data.usedAegisCrystal != 0,
            UsedAegisFruit = data.usedAegisFruit != 0,
            UsedArcaneCrystal = data.usedArcaneCrystal != 0,
            UsedGalaxyPearl = data.usedGalaxyPearl != 0,
            UsedGummyWorm = data.usedGummyWorm != 0,
            UsedAmbrosia = data.usedAmbrosia != 0,
            UnlockedSuperCart = data.unlockedSuperCart != 0,
            EnabledSuperCart = data.enabledSuperCart != 0,
            DeathsPve = data.deathsPVE,
            DeathsPvp = data.deathsPVP,
            VoiceVariant = data.voiceVariant ?? 0,
            VoicePitchOffset = data.voicePitchOffset ?? 0f,
            Team = data.team
        };
    }

    private static readonly string[] ExpectedColumns =
    {
        "Account", "Health", "MaxHealth", "Mana", "MaxMana", "Inventory", "extraSlot", "spawnX", "spawnY",
        "skinVariant", "hair", "hairDye", "hairColor", "pantsColor", "shirtColor", "underShirtColor",
        "shoeColor", "hideVisuals", "skinColor", "eyeColor", "questsCompleted", "usingBiomeTorches",
        "happyFunTorchTime", "unlockedBiomeTorches", "currentLoadoutIndex", "ateArtisanBread",
        "usedAegisCrystal", "usedAegisFruit", "usedArcaneCrystal", "usedGalaxyPearl", "usedGummyWorm",
        "usedAmbrosia", "unlockedSuperCart", "enabledSuperCart", "deathsPVE", "deathsPVP",
        "voiceVariant", "voicePitchOffset", "team"
    };

    /// <summary>只在一次服务器生命周期里提示一次缺列，避免批量导出时刷满日志。</summary>
    private static void WarnAboutMissingColumns(Dictionary<string, int> columns)
    {
        if (schemaWarningLogged)
        {
            return;
        }

        schemaWarningLogged = true;

        List<string> missing = ExpectedColumns.Where(column => !columns.ContainsKey(column)).ToList();
        if (missing.Count != 0)
        {
            TShock.Log.Warn(
                $"[TShockPlrExporter] tsCharacter 缺少 {missing.Count} 个预期列，这些字段将使用默认值：" +
                string.Join("、", missing));
        }
    }

    private static object? GetValue(IDataReader reader, Dictionary<string, int> columns, string name)
    {
        if (!columns.TryGetValue(name, out int ordinal) || reader.IsDBNull(ordinal))
        {
            return null;
        }

        return reader.GetValue(ordinal);
    }

    // 统一走 Convert：SQLite 与 MySQL 对同一列返回的 CLR 类型不一定相同
    // （例如 long 与 int、decimal 与 double），直接 GetInt32 会在某一侧抛 InvalidCastException。
    private static int GetInt(IDataReader reader, Dictionary<string, int> columns, string name)
    {
        object? value = GetValue(reader, columns, name);
        return value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static int? GetNullableInt(IDataReader reader, Dictionary<string, int> columns, string name)
    {
        object? value = GetValue(reader, columns, name);
        return value is null ? null : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static float GetFloat(IDataReader reader, Dictionary<string, int> columns, string name)
    {
        object? value = GetValue(reader, columns, name);
        return value is null ? 0f : Convert.ToSingle(value, CultureInfo.InvariantCulture);
    }

    private static bool GetBool(IDataReader reader, Dictionary<string, int> columns, string name)
    {
        return GetInt(reader, columns, name) != 0;
    }

    private static string GetString(IDataReader reader, Dictionary<string, int> columns, string name)
    {
        object? value = GetValue(reader, columns, name);
        return value is null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static Item[] DecodeInventory(string encoded)
    {
        Item[] items = new Item[NetItem.MaxInventory];
        for (int i = 0; i < items.Length; i++)
        {
            items[i] = new Item();
        }

        if (string.IsNullOrWhiteSpace(encoded))
        {
            return items;
        }

        string[] parts = encoded.Split('~');
        int count = Math.Min(parts.Length, items.Length);
        for (int i = 0; i < count; i++)
        {
            NetItem netItem = NetItem.Parse(parts[i]);
            items[i] = netItem.NetId == 0 || netItem.Stack <= 0
                ? new Item()
                : NetItemToItem(netItem);
        }

        return items;
    }

    private static Item NetItemToItem(NetItem netItem)
    {
        Item item = new();
        item.netDefaults(netItem.NetId);
        item.stack = Math.Max(0, netItem.Stack);
        item.prefix = netItem.PrefixId;
        item.favorited = netItem.Favorited;
        return item;
    }

    private static Color DecodeColor(int? encodedColor, Color fallback)
    {
        if (!encodedColor.HasValue)
        {
            return fallback;
        }

        int value = encodedColor.Value;
        byte r = (byte)(value & 0xff);
        byte g = (byte)((value >> 8) & 0xff);
        byte b = (byte)((value >> 16) & 0xff);
        return new Color(r, g, b);
    }

    private static bool[] DecodeBoolArray(int? encodedBools, int minimumLength)
    {
        int value = encodedBools ?? 0;
        bool[] result = new bool[minimumLength];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = (value & (1 << i)) != 0;
        }

        return result;
    }
}
