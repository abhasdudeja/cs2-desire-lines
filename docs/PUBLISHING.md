# Publishing Desire Lines to Paradox Mods

This follows the toolchain page of the CS2 wiki (https://cs2.paradoxwikis.com/Modding_Toolchain, "How to publish a Code Mod", verified there for game 1.1.12 f1) and the official C# mod template that ships with the game (`ColossalOrder.ModTemplate`, in `Cities2_Data\Content\Game\.ModdingToolchain`). The project has the same three pieces the template has:

| piece | here |
|---|---|
| the listing (name, descriptions, thumbnail, screenshots, version, game version) | `src/CS2Od/Properties/PublishConfiguration.xml` |
| the three publish profiles | `src/CS2Od/Properties/PublishProfiles/PublishNewMod.pubxml` (command `Publish`), `PublishNewVersion.pubxml` (`NewVersion`), `UpdatePublishedConfiguration.pubxml` (`Update`) |
| the property that points the build at the listing | `<PublishConfigurationPath>` in `src/CS2Od/CS2Od.csproj` (the toolchain's `Mod.targets` runs `ModPublisher.exe <command> <listing> -c <content folder>` after `dotnet publish`) |

`tests/test_publish_config.py` checks the listing and the profiles against the template.

## What gets uploaded
The CONTENT is the folder the build deploys to: `%CSII_LOCALMODSPATH%\CS2Od` (`CS2Od.dll`, the Burst files `CS2Od_win_x86_64.dll` / `.so` / `.bundle`, `CS2Od.mjs`, `.pdb`). So build the UI first, then the DLL, and look at that folder before you publish. Nothing else (the lab mod, the saved data in `ModsData`) is in it.

## Before the first upload (checklist)
1. **Toolchain** green in Options > Modding (it is on this machine: Unity, .NET SDK, Node.js, the mod project and the templates are installed).
2. **Log in to your Paradox account in the game** (launch the game, sign in). The wiki: "After that the mod publisher will auto login using this account."
3. **Only Desire Lines in the Mods folder.** The lab mod `CS2Bridge` registers its own OD panel and hotkey. To disable a local mod put a dot before its folder name (`Mods\.CS2Bridge`), as the wiki says; a folder with another name under the game's data folder can still be scanned.
4. **Final images.** `Properties/Thumbnail.png` and `Properties/Screenshots/*.png` are interim captures from the game: replace them with the final set (the wiki gives no size or format limits for them; the interim files are about 2 MB PNGs, convert them to JPEG or smaller PNGs if the upload refuses them).
5. **Tags** are empty on purpose: the wiki does not list the allowed tag names. Add the ones the Paradox Mods page offers later with `UpdatePublishedConfiguration`.
6. Read the listing once more: `DisplayName`, `ShortDescription`, `LongDescription` (markdown subset: headings, bullets, bold; no indentation), `ModVersion` 0.9.0, `GameVersion` 1.6.*.

## Publish a new mod (first upload)
```powershell
cd D:\GitHub\cs2-od-analyzer
cd ui; npm run build; cd ..
dotnet publish src/CS2Od -c Release -p:PublishProfile=PublishNewMod
```
This is the same as selecting `PublishNewMod` in Visual Studio / Rider. When it finishes, the console shows the **ModID** (a number, typically 6 digits). Paste it into `<ModId Value="..." />` in `PublishConfiguration.xml` and commit: both other profiles need it.

## Publish a new version
Raise `ModVersion`, write the `ChangeLog` (markdown subset), then
```powershell
dotnet publish src/CS2Od -c Release -p:PublishProfile=PublishNewVersion
```

## Change only the listing (text, images, tags, links)
```powershell
dotnet publish src/CS2Od -c Release -p:PublishProfile=UpdatePublishedConfiguration
```
(`Update` does not rebuild: `Mod.targets` sets NeedBuild to false for that command.)

## After the upload
Subscribe to the mod from the game's Mods menu on a clean profile and check the panel, the options page and the notification once; then remove the local copy under `Mods` so the game does not load both.
