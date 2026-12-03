using System.Reflection;
using Terraria;
using TShockAPI;
using TShockAPI.DB;
using TShockPlrExporter.Data;
using Xunit;

namespace TShockPlrExporter.Tests;

public class OnlineSnapshotTests
{
    [Fact]
    public void CaptureCharacter_DetachesHideArrayAndUsesServerDeathCounts()
    {
        Player character = new()
        {
            statLife = 250,
            statLifeMax = 400,
            numberOfDeathsPVE = 1,
            numberOfDeathsPVP = 2
        };
        character.hideVisibleAccessory[0] = true;
        TSPlayer player = CreateOfflinePlayer(character);
        player.sscDeathsPVE = 7;
        player.sscDeathsPVP = 9;

        PlayerData snapshot = Plugin.CaptureCharacter(player);
        character.hideVisibleAccessory[0] = false;
        character.statLife = 1;

        Assert.True(snapshot.hideVisuals[0]);
        Assert.Equal(250, snapshot.health);
        Assert.Equal(7, snapshot.deathsPVE);
        Assert.Equal(9, snapshot.deathsPVP);
        CharacterRecord record = CharacterDatabase.FromPlayerData(12, snapshot);
        snapshot.hideVisuals[0] = false;
        Assert.True(record.HideVisuals[0]);
        Assert.Equal(12, record.Account);
        Assert.Equal(7, record.DeathsPve);
        Assert.Equal(9, record.DeathsPvp);
    }

    [Fact]
    public void IsTargetSession_IncludesAuthenticatedUnspawnedPlayer()
    {
        TSPlayer player = CreateOfflinePlayer(new Player());
        Assert.False(player.Active);
        Assert.True(Plugin.IsTargetSession(player, 12));
        Assert.False(Plugin.IsTargetSession(player, 13));
        player.IsLoggedIn = false;
        Assert.False(Plugin.IsTargetSession(player, 12));
        Assert.False(Plugin.IsTargetSession(null, 12));
    }

    private static TSPlayer CreateOfflinePlayer(Player character)
    {
        TSPlayer player = new OfflinePlayer("Alice")
        {
            Account = new UserAccount { ID = 12, Name = "Alice" },
            IsLoggedIn = true
        };
        FieldInfo field = typeof(TSPlayer).GetField("FakePlayer", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("找不到 FakePlayer");
        field.SetValue(player, character);
        return player;
    }

    private sealed class OfflinePlayer(string name) : TSPlayer(name);
}
