using Terraria;
using Terraria.ID;
using TShockPlrExporter.Importing;
using Xunit;

namespace TShockPlrExporter.Tests;

public class ImportConversionTests
{
    [Fact]
    public void ClampForImport_ClampsValueAndRecordsWarning()
    {
        List<string> warnings = new();

        int actual = PlrImporter.ClampForImport("hair", 500, 0, 9, warnings);

        Assert.Equal(9, actual);
        string warning = Assert.Single(warnings);
        Assert.Contains("hair", warning);
        Assert.Contains("500", warning);
        Assert.Contains("9", warning);
    }

    [Theory]
    [InlineData(-50, -1, -10, -1, 1, 100, 0, 0)]
    [InlineData(999, 400, 999, 200, 400, 400, 200, 200)]
    [InlineData(80, 100, 20, 200, 80, 100, 20, 200)]
    public void NormalizeImportedPlayer_ClampsLifeAndMana(
        int life,
        int maxLife,
        int mana,
        int maxMana,
        int expectedLife,
        int expectedMaxLife,
        int expectedMana,
        int expectedMaxMana)
    {
        Player player = CreateValidPlayer();
        player.statLife = life;
        player.statLifeMax = maxLife;
        player.statMana = mana;
        player.statManaMax = maxMana;

        IReadOnlyList<string> warnings = PlrImporter.NormalizeImportedPlayer(player);

        Assert.Equal(expectedLife, player.statLife);
        Assert.Equal(expectedMaxLife, player.statLifeMax);
        Assert.Equal(expectedMana, player.statMana);
        Assert.Equal(expectedMaxMana, player.statManaMax);
        AssertWarning(warnings, nameof(player.statLife), life != expectedLife);
        AssertWarning(warnings, nameof(player.statLifeMax), maxLife != expectedMaxLife);
        AssertWarning(warnings, nameof(player.statMana), mana != expectedMana);
        AssertWarning(warnings, nameof(player.statManaMax), maxMana != expectedMaxMana);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(int.MaxValue, true)]
    public void NormalizeImportedPlayer_ClampsAppearanceAndLoadoutToRuntimeBounds(int value, bool upperBound)
    {
        Player player = CreateValidPlayer();
        player.skinVariant = value;
        player.hair = value;
        player.team = value;
        player.CurrentLoadoutIndex = value;

        IReadOnlyList<string> warnings = PlrImporter.NormalizeImportedPlayer(player);

        Assert.Equal(upperBound ? Math.Max(0, PlayerVariantID.Count - 1) : 0, player.skinVariant);
        Assert.Equal(upperBound ? Math.Max(0, Main.maxHairStyles - 1) : 0, player.hair);
        Assert.Equal(upperBound ? Math.Max(0, Main.teamColor.Length - 1) : 0, player.team);
        Assert.Equal(upperBound ? player.Loadouts.Length - 1 : 0, player.CurrentLoadoutIndex);
        AssertWarning(warnings, nameof(player.skinVariant), changed: true);
        AssertWarning(warnings, nameof(player.hair), changed: true);
        AssertWarning(warnings, nameof(player.team), changed: true);
        AssertWarning(warnings, nameof(player.CurrentLoadoutIndex), changed: true);
        Assert.Equal(4, warnings.Count);
    }

    [Fact]
    public void NormalizeImportedPlayer_ClampsNegativeProgressAndDeathCounts()
    {
        Player player = CreateValidPlayer();
        player.anglerQuestsFinished = -1;
        player.numberOfDeathsPVE = -2;
        player.numberOfDeathsPVP = int.MinValue;

        IReadOnlyList<string> warnings = PlrImporter.NormalizeImportedPlayer(player);

        Assert.Equal(0, player.anglerQuestsFinished);
        Assert.Equal(0, player.numberOfDeathsPVE);
        Assert.Equal(0, player.numberOfDeathsPVP);
        AssertWarning(warnings, nameof(player.anglerQuestsFinished), changed: true);
        AssertWarning(warnings, nameof(player.numberOfDeathsPVE), changed: true);
        AssertWarning(warnings, nameof(player.numberOfDeathsPVP), changed: true);
        Assert.Equal(3, warnings.Count);
    }

    [Fact]
    public void NormalizeImportedPlayer_PreservesValidBoundaryValuesWithoutWarnings()
    {
        Player player = CreateValidPlayer();
        player.statLife = 500;
        player.statLifeMax = 500;
        player.statMana = 200;
        player.statManaMax = 200;
        player.skinVariant = Math.Max(0, PlayerVariantID.Count - 1);
        player.hair = Math.Max(0, Main.maxHairStyles - 1);
        player.team = Math.Max(0, Main.teamColor.Length - 1);
        player.CurrentLoadoutIndex = player.Loadouts.Length - 1;
        player.anglerQuestsFinished = int.MaxValue;
        player.numberOfDeathsPVE = int.MaxValue;
        player.numberOfDeathsPVP = int.MaxValue;

        IReadOnlyList<string> warnings = PlrImporter.NormalizeImportedPlayer(player);

        Assert.Equal(500, player.statLife);
        Assert.Equal(500, player.statLifeMax);
        Assert.Equal(200, player.statMana);
        Assert.Equal(200, player.statManaMax);
        Assert.Equal(Math.Max(0, PlayerVariantID.Count - 1), player.skinVariant);
        Assert.Equal(Math.Max(0, Main.maxHairStyles - 1), player.hair);
        Assert.Equal(Math.Max(0, Main.teamColor.Length - 1), player.team);
        Assert.Equal(player.Loadouts.Length - 1, player.CurrentLoadoutIndex);
        Assert.Equal(int.MaxValue, player.anglerQuestsFinished);
        Assert.Equal(int.MaxValue, player.numberOfDeathsPVE);
        Assert.Equal(int.MaxValue, player.numberOfDeathsPVP);
        Assert.Empty(warnings);
    }

    [Fact]
    public void NormalizeImportedPlayer_PreservesMinimumValidValuesWithoutWarnings()
    {
        Player player = CreateValidPlayer();
        player.statLife = 1;
        player.statLifeMax = 100;
        player.statMana = 0;
        player.statManaMax = 0;

        IReadOnlyList<string> warnings = PlrImporter.NormalizeImportedPlayer(player);

        Assert.Equal(1, player.statLife);
        Assert.Equal(100, player.statLifeMax);
        Assert.Equal(0, player.statMana);
        Assert.Equal(0, player.statManaMax);
        Assert.Equal(0, player.skinVariant);
        Assert.Equal(0, player.hair);
        Assert.Equal(0, player.team);
        Assert.Equal(0, player.CurrentLoadoutIndex);
        Assert.Equal(0, player.anglerQuestsFinished);
        Assert.Equal(0, player.numberOfDeathsPVE);
        Assert.Equal(0, player.numberOfDeathsPVP);
        Assert.Empty(warnings);
    }

    private static Player CreateValidPlayer()
    {
        return new Player
        {
            loadStatus = StatusID.Ok,
            statLife = 100,
            statLifeMax = 100,
            statMana = 0,
            statManaMax = 0,
            skinVariant = 0,
            hair = 0,
            team = 0,
            CurrentLoadoutIndex = 0,
            anglerQuestsFinished = 0,
            numberOfDeathsPVE = 0,
            numberOfDeathsPVP = 0
        };
    }

    private static void AssertWarning(IReadOnlyList<string> warnings, string field, bool changed)
    {
        Assert.Equal(changed ? 1 : 0, warnings.Count(warning =>
            warning.StartsWith($"{field} 值 ", StringComparison.Ordinal)));
    }

    [Fact]
    public void ClampForImport_LeavesValidValueUnchanged()
    {
        List<string> warnings = new();

        int actual = PlrImporter.ClampForImport("team", 2, 0, 5, warnings);

        Assert.Equal(2, actual);
        Assert.Empty(warnings);
    }
}
