using System.Runtime.CompilerServices;
using Terraria;
using TShockAPI;
using TShockAPI.Configuration;

namespace TShockPlrExporter.Tests;

internal static class TerrariaTestBootstrap
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        // 服务器入口在访问 Main 前设置 SavePath；单元测试也必须遵守同一初始化顺序。
        Program.SavePath = Path.GetTempPath();
        TShock.Config = new TShockConfig();
        TShock.ServerSideCharacterConfig = new ServerSideConfig();
        TShock.Utils = TShockAPI.Utils.Instance;
    }
}
