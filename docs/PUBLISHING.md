# Publishing Desire Lines to Paradox Mods

This follows the toolchain page of the CS2 wiki (https://cs2.paradoxwikis.com/Modding_Toolchain, "How to publish a Code Mod", verified there for game 1.1.12 f1) and the official C# mod template that ships with the game (`ColossalOrder.ModTemplate`, in `Cities2_Data\Content\Game\.ModdingToolchain`). The project has the same three pieces the template has:

| piece | here |
|---|---|
| the listing (name, descriptions, thumbnail, screenshots, version, game version) | `src/CS2Od/Properties/PublishConfiguration.xml` |
| the three publish profiles | `src/CS2Od/Properties/PublishProfiles/PublishNewMod.pubxml` (command `Publish`), `PublishNewVersion.pubxml` (`NewVersion`), `UpdatePublishedConfiguration.pubxml` (`Update`) |
| the property that points the build at the listing | `<PublishConfigurationPath>` in `src/CS2Od/CS2Od.csproj` |

`tests/test_publish_config.py` checks the listing, the image sizes and the profiles against the template.

## What gets uploaded
The CONTENT is the folder the build deploys to: `%CSII_LOCALMODSPATH%\CS2Od` (`CS2Od.dll`, the Burst files `CS2Od_win_x86_64.dll` / `.so` / `.bundle`, `CS2Od.mjs`, `.pdb`). So build the UI first, then the DLL, and look at that folder before you publish. Nothing else (the lab mod, the saved data in `ModsData`) is in it.

## Before the first upload (checklist)
1. **Toolchain** green in Options > Modding (Unity, .NET SDK, Node.js, the mod project and the templates installed).
2. **Log in to your Paradox account in the game** (or have the Paradox Launcher signed in). The wiki: "After that the mod publisher will auto login using this account."
3. **Close the game** while building: the build deletes and re-copies `Mods\CS2Od`, and a running game locks the files (MSB3231).
4. **Only Desire Lines in the Mods folder.** The lab mod `CS2Bridge` registers its own OD panel and hotkey. To disable a local mod put a dot before its folder name (`Mods\.CS2Bridge`), as the wiki says; a folder with another name under the game's data folder can still be scanned.
5. **Images:** each file must be **under 2.1 MB** (the publisher says "Image size should not exceed 2.1 MB"; the test keeps them under 2 MB). `Thumbnail.png` is 800x450, the screenshots 1280-1600 px wide. The files are interim captures from the game: replace them with the final set, staying under the limit.
6. **Tags** are empty on purpose: the wiki does not list the allowed tag names (the publisher adds "Code Mod" itself). Add the ones the Paradox Mods page offers later with `Update`.
7. Read the listing once more: `DisplayName`, `ShortDescription`, `LongDescription` (markdown subset: headings, bullets, bold; no indentation), `ModVersion` 0.9.5, `GameVersion` 1.6.*.

## Release script (the short way)
Raise `ModVersion`, add a `# <version>` entry at the top of `ChangeLog`, commit and push to `main`, close the game, then from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\release.ps1
```

`release.ps1` updates `main`, runs the tests, moves your other local mods out of the Mods folder, builds the panel and the DLL, checks the deployed files, shows the change log and uploads only after you type the version number. Then it deletes the local `CS2Od` build and moves the other mods back (also when a step fails). A failed step stops it before the upload. `-NoPublish` only tests and builds, to try the mod in the game; `-SkipTests` leaves the tests out; `-KeepLocal` keeps the local build; `-PublisherPath` names `ModPublisher.exe` when `CSII_MODPUBLISHERPATH` is not set. The steps by hand are below.

## How to run the publisher (what worked)
`dotnet publish -p:PublishProfile=...` and `--no-build` both went wrong here: a second build running at the same time hung the Unity post-processor, and `--no-build` left the content folder empty (`-c ""`). So: build once, alone, with the game closed, then run `ModPublisher.exe` yourself **from `src\CS2Od`**. The publisher resolves the image paths in the listing against the CURRENT directory, so running it from the repository root fails with "could not find ...\Properties\Screenshots\...".

```powershell
cd D:\GitHub\cs2-od-analyzer\ui; npm run build
cd D:\GitHub\cs2-od-analyzer; dotnet build src/CS2Od -c Release
cd src\CS2Od
```

The publisher is `%CSII_MODPUBLISHERPATH%` (`...\Cities2_Data\Content\Game\.ModdingToolchain\ModPublisher\ModPublisher.exe`) and the content folder is `%CSII_LOCALMODSPATH%\CS2Od`.

## Publish a new mod (first upload)
```powershell
& "E:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\ModPublisher\ModPublisher.exe" Publish "Properties\PublishConfiguration.xml" -c "C:\Users\amdud\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\CS2Od" -v 2>&1 | Tee-Object publish.log
```
When it finishes it prints the **ModID**. Paste it into `<ModId Value="..." />` in `PublishConfiguration.xml` and commit: the other two commands need it.

## Publish a new version
Raise `ModVersion`, write the `ChangeLog` (markdown subset), rebuild, then run the same command with `NewVersion` instead of `Publish`.

## Change only the listing (text, images, tags, links)
Same command with `Update`, and no `-c` and no rebuild.

## After the upload
Subscribe to the mod from the game's Mods menu on a clean profile and check the panel, the options page and the notification once; then remove the local copy under `Mods` so the game does not load both.
