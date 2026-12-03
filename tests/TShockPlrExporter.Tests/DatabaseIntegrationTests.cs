using System.Data;
using System.Reflection;
using Microsoft.Data.Sqlite;
using TShockAPI;
using TShockPlrExporter.Data;
using Xunit;

namespace TShockPlrExporter.Tests;

public class DatabaseIntegrationTests
{
    [Fact]
    public void UpsertCharacter_InsertsAndUpdatesSqliteRow()
    {
        using SqliteConnection connection = OpenSchema();
        using CharacterDatabase database = Wrap(connection);
        PlayerData data = new(includingStarterInventory: false) { health = 250, maxHealth = 400 };
        database.UpsertCharacter(12, data);
        Assert.Equal(250, database.ReadCharacter(12)?.Health);
        data.health = 100;
        database.UpsertCharacter(12, data);
        Assert.Equal(100, database.ReadCharacter(12)?.Health);
    }

    [Fact]
    public void UpsertCharacter_PreCanceledTokenDoesNotWrite()
    {
        using SqliteConnection connection = OpenSchema();
        using CharacterDatabase database = Wrap(connection);
        using CancellationTokenSource cancel = new();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => database.UpsertCharacter(
            12, new PlayerData(includingStarterInventory: false), cancel.Token));
        Assert.False(database.CharacterExists(12));
    }

    [Fact]
    public void UpsertCharacter_CancellationDuringExecuteRollsBackInsert()
    {
        using SqliteConnection connection = OpenSchema();
        using CancellationTokenSource cancel = new();
        connection.CreateFunction("cancel_import", () => { cancel.Cancel(); return 1; });
        using (SqliteCommand trigger = connection.CreateCommand())
        {
            trigger.CommandText = "CREATE TRIGGER cancel_after_insert AFTER INSERT ON tsCharacter BEGIN SELECT cancel_import(); END;";
            trigger.ExecuteNonQuery();
        }

        using CharacterDatabase database = Wrap(connection);
        Assert.Throws<OperationCanceledException>(() => database.UpsertCharacter(
            12, new PlayerData(includingStarterInventory: false), cancel.Token));
        Assert.False(database.CharacterExists(12));
    }

    [Fact]
    public void UpsertCharacter_ExecutionFailurePreservesExistingRow()
    {
        using SqliteConnection connection = OpenSchema();
        using CharacterDatabase database = Wrap(connection);
        PlayerData data = new(includingStarterInventory: false) { health = 250 };
        database.UpsertCharacter(12, data);
        using (SqliteCommand trigger = connection.CreateCommand())
        {
            trigger.CommandText = "CREATE TRIGGER reject_update BEFORE UPDATE ON tsCharacter BEGIN SELECT RAISE(ABORT, 'test rollback'); END;";
            trigger.ExecuteNonQuery();
        }

        data.health = 1;
        Assert.Throws<SqliteException>(() => database.UpsertCharacter(12, data));
        Assert.Equal(250, database.ReadCharacter(12)?.Health);
    }

    private static SqliteConnection OpenSchema()
    {
        SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        string[] fields =
        {
            "Health", "MaxHealth", "Mana", "MaxMana", "extraSlot", "spawnX", "spawnY", "skinVariant", "hair", "hairDye",
            "hairColor", "pantsColor", "shirtColor", "underShirtColor", "shoeColor", "hideVisuals", "skinColor", "eyeColor",
            "questsCompleted", "usingBiomeTorches", "happyFunTorchTime", "unlockedBiomeTorches", "currentLoadoutIndex",
            "ateArtisanBread", "usedAegisCrystal", "usedAegisFruit", "usedArcaneCrystal", "usedGalaxyPearl", "usedGummyWorm",
            "usedAmbrosia", "unlockedSuperCart", "enabledSuperCart", "deathsPVE", "deathsPVP", "voiceVariant", "team"
        };
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE tsCharacter (Account INTEGER PRIMARY KEY, Inventory TEXT, voicePitchOffset REAL, "
            + string.Join(", ", fields.Select(field => field + " INTEGER")) + ");";
        command.ExecuteNonQuery();
        return connection;
    }

    private static CharacterDatabase Wrap(IDbConnection connection)
    {
        ConstructorInfo constructor = typeof(CharacterDatabase).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, types: new[] { typeof(IDbConnection), typeof(StorageBackend) }, modifiers: null)
            ?? throw new InvalidOperationException("找不到 CharacterDatabase 构造函数");
        return (CharacterDatabase)constructor.Invoke(new object[] { connection, StorageBackend.Sqlite });
    }
}
