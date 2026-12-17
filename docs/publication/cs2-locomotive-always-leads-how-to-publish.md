# How to publish Locomotive Always Leads on Paradox Mods

Read on 2026-12-16 from the modding toolchain of game version 1.7.0f1 (`Mod.targets`, `ModPublisher.dll`). Only the PO publishes.

A code mod is not uploaded from inside the game, unlike an asset. A command builds the mod and then starts the toolchain's `ModPublisher.exe`, which uploads the build together with everything in `Properties/PublishConfiguration.xml`: name, descriptions, picture, screenshots, tag and version. It signs in with the account that is signed in to Paradox Mods in the game; no password is typed anywhere.

## First publication

1. Be signed in to Paradox Mods in the game (once is enough), then close the game.
2. In the project folder: `dotnet publish -c Release -p:PublishProfile=PublishNewMod -tl:off`. This publishes; there is no second question. Without `-tl:off` the output hides the messages of the publisher, including the number of the mod.
3. The output shows the number of the new mod. Write it into `<ModId Value="" />` in `Properties/PublishConfiguration.xml` and commit. Without it, the next command would make a second mod.
4. Check the page on Paradox Mods. New mods start as Hidden, visible only to the author ([Paradox Mods, Dev Diary #3](https://mods.paradoxplaza.com/news/dev-diary-3)); the publisher has no setting for it.
5. Make the mod visible with "Change Visibility", on the website or in the game. The GitHub repository must be public by then, because the description links to it.
6. Remove the local copy from the game's `Mods` folder, then subscribe to the mod. Otherwise the game would find it twice.

## Later

| What | Command |
|---|---|
| New version (raise `ModVersion`, write `ChangeLog`) | `dotnet publish -c Release -p:PublishProfile=PublishNewVersion -tl:off` |
| Only texts and pictures | `dotnet publish -c Release -p:PublishProfile=UpdatePublishedConfiguration -tl:off` |

Both commands replace the description on Paradox Mods with the one in `Properties/PublishConfiguration.xml`. The page may have been edited on the website since: compare it with the file first and bring such changes into the file.

## Differences from the toolchain

The toolchain uploads the copy in the game's `Mods` folder. This project never installs itself, so that copy may be an older version; the targets `MakePackage` and `PublishOwnPackage` in the csproj make the publisher upload the fresh package from `bin\package` instead. The package holds only the DLL and the list of exceptions. The `.pdb` files and the Burst libraries stay out: the code uses no Burst, and they contain local paths with the user name.

The publisher knows an optional element `<AiTag Value="..." />` (disclosure of the use of AI). The valid values are only known to the server.
