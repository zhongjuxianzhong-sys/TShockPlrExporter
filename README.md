# TShockPlrExporter

**English** | [简体中文](README.zh-CN.md)

Export and import Terraria player characters (`.plr` files) on your TShock server — without losing saves or lagging your server.

## What Does This Plugin Do?

When a TShock server enables **Server-Side Characters (SSC)**, players' characters live inside the server database instead of on their own computers. **TShockPlrExporter** lets server admins convert characters back and forth cleanly:

- **Export (Server → `.plr`):** Turn one player's character—or everyone's—into standard Terraria `.plr` save files so players can keep them in single-player or move to another server.
- **Import (`.plr` → Server):** Load a standard `.plr` file onto an existing player's TShock account.
- **Safe by default:** Runs in the background so your server won't freeze, automatically backs up a player's old character before overwriting it, rejects broken `.plr` files before touching anything, and works automatically with **SQLite, MySQL, and PostgreSQL**.

## Compatibility

| Item | Version / Requirement |
| --- | --- |
| Plugin Version | `1.4.1` |
| TShock | `6.2.1` *(PostgreSQL requires TShock `6.2+`)* |
| Terraria | `1.4.5.8` |
| .NET Runtime | `.NET 9.0` |
| Server Mode | Server-Side Characters (SSC) enabled |
| Database | SQLite, MySQL, or PostgreSQL *(auto-detected from `tshock/config.json`)* |

## Quick Start (Installation)

1. **Download the plugin**
   Download `TShockPlrExporter.dll` from [GitHub Releases](https://github.com/zhongjuxianzhong-sys/TShockPlrExporter/releases) (or [build it from source](#building-from-source)).
   > You only need this single `TShockPlrExporter.dll` file. Do **not** copy extra TShock, Terraria, or database DLL files into `ServerPlugins`.

2. **Copy it to your server**
   Place `TShockPlrExporter.dll` into your TShock server's `ServerPlugins` folder.

3. **Restart your server**
   Start or restart TShock. Look for `[TShockPlrExporter] v1.4.1 ...` in the server console to confirm it loaded. The plugin automatically creates its three working folders inside `tshock/`.

4. **Grant permissions (only needed for in-game admins)**
   The **server console** can already run every command out of the box. To allow in-game admins to use the commands, grant the permissions to your admin group (for example, `superadmin`):
   ```text
   /group addperm superadmin plrexporter.export
   /group addperm superadmin plrexporter.import
   ```
   *(Replace `superadmin` with your actual admin group name if different.)*

## Step-by-Step Usage

### Export a Character (Server → `.plr` file)

1. Run one of these commands in the server console or in-game chat:
   ```text
   /player Alice      # Export by username
   /player 12         # Export by TShock account ID
   /player all        # Export every account that has SSC character data
   ```
2. You will immediately see a "task started" message, followed by a summary once the export finishes (bulk exports do not spam chat with one line per player).
3. Find the exported `.plr` file in `tshock/PlayerExports/`. Files are named `{Username}-{AccountID}.plr` (for example, `Alice-12.plr`).
4. **To use it in single-player Terraria:** Copy the `.plr` file into Terraria's local `Players` folder (on Windows, usually `Documents\My Games\Terraria\Players`).

> **Online players:** If a player is currently online, the plugin exports a live snapshot of their current character without writing extra changes back to the database. Offline players export their last saved data.

### Import a Character (`.plr` file → Server)

1. Make sure the player **already has a registered account** on your TShock server. Importing updates an existing account; it does not create new accounts.
2. Copy the `.plr` file directly into `tshock/PlayerImports/` (for example, `tshock/PlayerImports/Alice.plr`).
3. Run `/playerimport` with the player's username (or account ID) and **only the filename** — do not include folder names or paths:
   ```text
   /playerimport Alice Alice.plr
   /playerimport 12 Alice.plr
   ```
4. Wait for the completion message. The plugin automatically handles the safety steps for you:
   - **Validates the file first:** Corrupted, incomplete, or newer-version `.plr` files are rejected before anyone is kicked or overwritten.
   - **Handles online players:** If the player is online, they are kicked and temporarily blocked from logging back in (including UUID auto-login) until the import finishes, so their old session cannot overwrite the new character.
   - **Backs up the old character:** If the account already has SSC character data, a backup `.plr` is saved to `tshock/PlayerSscBackups/` before overwriting.
5. Once you see the completion message, the player can log back in to load their new character.
6. The original `.plr` file in `tshock/PlayerImports/` is kept untouched (it is not deleted or moved automatically).

## Commands & Permissions

| Command | Alias | Permission | What It Does | Example |
| --- | --- | --- | --- | --- |
| `/player <username\|accountID\|all>` | `/exportplr` | `plrexporter.export` | Export one player or all SSC players to `.plr` files | `/player Alice` |
| `/playerimport <username\|accountID> <filename>` | `/importplr` | `plrexporter.import` | Import a `.plr` file from `tshock/PlayerImports` into an existing account | `/playerimport Alice Alice.plr` |

> **Tip for numeric usernames:** If you enter a pure number (such as `12`), the plugin searches by **Account ID** first. If no matching ID exists, it automatically searches by **Username**.

## Folders & Automatic Backups

All three folders are created automatically under `tshock/` when the plugin loads (you can also create them manually if needed):

| Folder | Purpose |
| --- | --- |
| `tshock/PlayerExports` | Output folder for exported `.plr` files. |
| `tshock/PlayerImports` | Put `.plr` files here before running `/playerimport`. Source files stay here after import. |
| `tshock/PlayerSscBackups` | Automatic backup of a player's previous SSC character before an import overwrites it. |

- **Safe file naming:** Exported files use `{Username}-{AccountID}.plr`. Special characters in usernames are replaced with `_`, so similar names (like `a/b` and `a_b`) never overwrite each other.
- **Automatic backup rotation:** In both `PlayerExports` and `PlayerSscBackups`, if a file with the same name already exists, the older file is renamed to `.plr.bak` with a millisecond timestamp. Up to **10** `.plr.bak` backups are kept per account (plus the latest `.plr`), and older backups are deleted automatically.
- **Verifying exports:** After writing a `.plr` file, the plugin checks that the file exists and is non-empty before reporting success.
- **Finding the exact path on hosting panels:** Chat summaries always show relative paths like `tshock/PlayerExports`. To see the full server path, search your TShock log for `[TShockPlrExporter]`.

## What Gets Exported

The plugin exports the SSC character fields stored by TShock `6.2.1`:

- Health / max health and mana / max mana
- Inventory, coins, ammo, armor, accessories, and dyes
- Portable storage: Piggy Bank, Safe, Defender's Forge, and Void Vault
- Trash slot
- All 3 equipment Loadouts
- Appearance: hairstyle, hair color, hair dye, skin/eye/clothing colors, skin variant, and voice settings
- Hidden accessory visibility toggles
- Angler quest count
- Permanent upgrades and buffs stored by TShock (such as Artisan Loaf, Aegis Crystal/Fruit, Arcane Crystal, Galaxy Pearl, Gummy Worm, Ambrosia, Biome Torches, and Minecart Upgrade Kit)
- PVE and PVP death counts

## Good to Know (Limits & Safety Tips)

- **SSC data only:** Only character data saved by TShock SSC can be exported. Client-side settings that TShock never stores cannot be recreated.
- **Existing accounts only:** Importing never creates new TShock accounts — the player must already be registered.
- **Character data only:** Passwords, permissions, UUIDs, regions, and other server data are never touched.
- **Filename-only imports:** `/playerimport` only accepts plain filenames directly inside `tshock/PlayerImports` (no subfolders, absolute paths, `..`, or web uploads).
- **One task at a time:** Export and import share one background queue. Wait for the current job to finish before running another.
- **Back up `tshock/` before major changes:** Automatic backups in `PlayerSscBackups` are converted `.plr` files, not raw database snapshots. For exact database recovery, always back up your `tshock` folder (especially your database) before bulk exports or imports.
- **Long-term backup retention:** Up to 10 `.plr.bak` files are kept per account; archive important backups elsewhere if you need longer history.
- **PostgreSQL support:** Requires TShock `6.2` or newer.
- **Plugin message language:** Runtime chat and console messages are currently printed in Chinese. Every server log line starts with `[TShockPlrExporter]` so it is easy to find.

## FAQ & Troubleshooting

### I only saw "task started" and never got a completion message

Console results are written directly to both the console and TShock logs. If you do not see a completion summary:

1. **Check the loaded version:** Look for `[TShockPlrExporter] v1.4.1` in your startup log. If you don't see the version number, `ServerPlugins` may still have an older DLL.
2. **Check the TShock log:** Search for `[TShockPlrExporter]` — the summary and any errors are always logged there.
3. **Run `/player` or `/playerimport` once more:** If it tells you another task has already been running for `N` seconds, the previous task is still busy. Database queries time out after 30 seconds; if it stays stuck longer than that, check the log or share it in an issue.

### It says export succeeded, but I can't find the file

Look in `tshock/PlayerExports/`. On hosting panels, the server's actual working directory can differ from the folder you are browsing. Search your TShock log for `[TShockPlrExporter]` — the completion log line includes the exact full directory path.

### It says "no matching account"

Make sure the player is registered on your server and (for exports) already has SSC character data saved. If their username has special characters or spaces, try using their TShock Account ID instead:

```text
/player 12
```

### It says another task is already running

Only one export or import task can run at a time. Wait until the current task prints its summary, then try again.

### Export or import failed and showed an 8-character ID

For security, in-game error messages hide server paths and detailed stack traces and only show a short code (for example, `3f2a1b9c`). Search that code in your TShock server log to see the exact cause.

### Some accounts failed during `/player all`

The plugin skips failed accounts and keeps exporting everyone else. The summary reports how many failed and lists up to 5 failed accounts. Search `[TShockPlrExporter]` or the 8-character ID in your TShock log for details on each failure.

### Import says "file not found"

Verify two things:
1. The `.plr` file is placed directly inside `tshock/PlayerImports/`.
2. Your command only passes the filename — for example `/playerimport Alice Alice.plr`, **not** `PlayerImports/Alice.plr`, an absolute path, or `..`.

### Why was the player kicked when I imported their character?

This is normal and intentional. If the player stayed online, their old session could overwrite the newly imported character. The plugin kicks them, waits until they are offline, writes the new character, and lets them log right back in once finished.

### Import failed — did I lose the player's old character?

No. Whenever an account already has SSC data, the plugin backs it up to `tshock/PlayerSscBackups/` before overwriting. If the import fails or is cancelled before committing, the database is left unchanged. To restore a backup manually, copy the backup `.plr` file into `tshock/PlayerImports/` and run `/playerimport`.

## Building from Source & Developer Docs

### Building from Source

Requires the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0):

```powershell
dotnet restore TShockPlrExporter.csproj
dotnet build TShockPlrExporter.csproj -c Release --no-restore --nologo
dotnet test tests/TShockPlrExporter.Tests/TShockPlrExporter.Tests.csproj -c Release --nologo
```

The compiled plugin is output to `bin/Release/net9.0/TShockPlrExporter.dll` (GitHub Actions also publishes this file as the `TShockPlrExporter-Release` artifact).

### Maintainer & Engineering Docs

Internal architecture, troubleshooting runbooks, and contributor guides *(currently written in Chinese)*:

- [`docs/README.md`](docs/README.md) — Documentation index and runbook directory
- [`docs/architecture.md`](docs/architecture.md) — Component boundaries, data flow, and concurrency invariants
- [`docs/runbooks/`](docs/runbooks/) — Operational runbooks (SSC, online players, databases, backups, main-thread queue)
- [`docs/decisions/`](docs/decisions/) — Architecture Decision Records (ADRs)
- [`CONTRIBUTING.md`](CONTRIBUTING.md) · [`SECURITY.md`](SECURITY.md) · [`LICENSE`](LICENSE)
