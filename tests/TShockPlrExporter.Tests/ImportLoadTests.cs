using Terraria;
using Terraria.ID;
using TShockPlrExporter.Data;
using TShockPlrExporter.Importing;
using Xunit;

namespace TShockPlrExporter.Tests;

public class ImportLoadTests
{
    [Fact]
    public void ValidateLoadedPlayer_RejectsMissingPlayer()
    {
        InvalidDataException exception = Assert.Throws<InvalidDataException>(
            () => PlrImporter.ValidateLoadedPlayer(null));

        Assert.Null(exception.InnerException);
    }

    [Fact]
    public void ValidateLoadedPlayer_RejectsUnknownErrorDespiteDefaultLoadouts()
    {
        Player player = new()
        {
            loadStatus = StatusID.UnknownError,
            statLife = -123
        };
        Assert.Equal(3, player.Loadouts.Length);

        InvalidDataException exception = Assert.Throws<InvalidDataException>(
            () => PlrImporter.ValidateLoadedPlayer(player));

        Assert.Null(exception.InnerException);
        Assert.Equal(-123, player.statLife);
    }

    [Fact]
    public void ValidateLoadedPlayer_RejectsLaterVersionDespiteDefaultLoadouts()
    {
        Player player = new()
        {
            loadStatus = StatusID.LaterVersion
        };
        Assert.Equal(3, player.Loadouts.Length);

        InvalidDataException exception = Assert.Throws<InvalidDataException>(
            () => PlrImporter.ValidateLoadedPlayer(player));

        Assert.Null(exception.InnerException);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ValidateLoadedPlayer_RejectsOkWithIncompleteLoadouts(int loadoutCount)
    {
        Player player = new()
        {
            loadStatus = StatusID.Ok
        };
        player.Loadouts = player.Loadouts.Take(loadoutCount).ToArray();

        InvalidDataException exception = Assert.Throws<InvalidDataException>(
            () => PlrImporter.ValidateLoadedPlayer(player));

        Assert.Contains("Loadout", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public void ValidateLoadedPlayer_AcceptsOkWithAllLoadoutsWithoutNormalizing()
    {
        Player player = new()
        {
            loadStatus = StatusID.Ok,
            statLife = -123
        };

        Player actual = PlrImporter.ValidateLoadedPlayer(player);

        Assert.Same(player, actual);
        Assert.Equal(-123, player.statLife);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(256)]
    public void Load_RejectsNonemptyRandomOrTruncatedFilesWithoutExposingPath(int length)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"TShockPlrExporter-load-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "corrupt.plr");
        byte[] bytes = new byte[256];
        Random random = new(12345);
        random.NextBytes(bytes);
        File.WriteAllBytes(path, bytes.AsSpan(0, length).ToArray());

        try
        {
            string resolvedPath = PlrImporter.ResolveInputPath(directory, "corrupt.plr");
            PlrImporter importer = new();
            ExportAccount account = new(42, "load-test");

            // 直接调用真实 API，避免导入器的安全错误包装掩盖 Terraria 未初始化的问题。
            Player nativePlayer = Player.LoadPlayer(resolvedPath, cloudSave: false).Player;
            Assert.NotNull(nativePlayer);
            Assert.NotEqual(StatusID.Ok, nativePlayer.loadStatus);

            InvalidDataException exception = Assert.Throws<InvalidDataException>(
                () => importer.Load(resolvedPath, account));

            Assert.DoesNotContain(path, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(directory, exception.Message, StringComparison.Ordinal);
            Assert.Null(exception.InnerException);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
