# Notice

## Unofficial Project

FFXIVSpanish Patcher is an unofficial fan-made localization tool.

This notice applies equally to the desktop application and to the Dalamud plugin
(FFXIV Spanish Translation Manager) published from this repository.

This project is not affiliated with, endorsed by, sponsored by, approved by, or supported by Square Enix.

Final Fantasy XIV, FFXIV, Square Enix, and all related names, trademarks, logos, text, assets, characters, locations, and other intellectual property are the property of their respective owners.

## No Game File Redistribution

This project does not include, distribute, sell, or provide Final Fantasy XIV game files.

The application is intended to operate only on files from a user's own local Final Fantasy XIV installation.

This covers the application and the plugin. The optional translated textures are artwork recreated by this project, not game files, and are hosted in a separate repository; see "Translated Textures" below.

The project does not provide access to Final Fantasy XIV, does not bypass game ownership, does not bypass subscriptions, does not bypass authentication, and does not bypass any licensing restrictions.

## No Modification of the Original Installation

FFXIVSpanish Patcher is designed to generate separate mod package files for user-side installation through compatible mod tools.

The application is not intended to permanently modify or replace the original Final Fantasy XIV installation files.

Users are responsible for understanding and complying with the terms, rules, and policies that apply to their own use of Final Fantasy XIV and any third-party modding tools.

## Localization Data

Original Spanish translations, glossaries, terminology choices, localization notes, and other linguistic assets authored for this project belong to their respective authors unless explicitly stated otherwise.

Unless a specific file or directory states otherwise, the MIT License in this repository applies only to the application source code and not to localization data, translation files, glossaries, extracted game text, generated mod packages, or other non-code assets.

## Translated Textures

Translated textures are optional and disabled by default. They are not included in the application
or in the plugin: when the user enables them, they are downloaded from a separate data repository,
[FFXIV-Spanish-Textures](https://github.com/JadeArkadian/FFXIV-Spanish-Textures), and stored in a
local cache that the user can empty at any time. That repository carries its own notice.

The textures are recreations made by this project so that labels the game draws as images can be
shown in Spanish. They are not covered by the MIT License and are not published under any open
license. The names, logos and design elements they recreate remain the property of Square Enix.
Rights holders can request removal by opening an issue in that repository.

## Third-Party Tools and Dependencies

This project may interoperate with third-party tools or libraries. Those tools and libraries remain subject to their own licenses, terms, and notices.

Mention of third-party projects does not imply endorsement by their authors or maintainers.

The application uses Markdig to parse the maintainer-authored translation milestone Markdown.
Markdig is distributed under the BSD 2-Clause License. AvaloniaEdit provides the virtualized,
selectable log surface and is distributed under the MIT License. Avalonia, CommunityToolkit.Mvvm,
Lumina, Lumina.Excel, Tmds.DBus.Protocol, xUnit and other development/runtime dependencies remain
subject to their respective licenses and copyright notices as distributed by their authors.
ZstdSharp.Port provides the managed Zstandard codec and is distributed under the MIT License.

The Dalamud plugin is built with Dalamud.NET.Sdk (MIT License) and DalamudPackager (EUPL-1.2). Both
are build-time tools and are not redistributed. At runtime the plugin is loaded by Dalamud and talks
to Penumbra through Penumbra's public IPC interface. No Dalamud or Penumbra source code or binaries
are included in this repository or in the plugin package; both remain subject to their own licenses.

The interface embeds Noto Serif for consistent editorial headings across Windows, Linux and macOS.
Noto Serif is copyright The Noto Project Authors and is distributed under the SIL Open Font License
1.1. A copy of that license is included at `src/FFXIVSpanishPatcher.App/Assets/Fonts/OFL.txt`.

## No Warranty

This project is provided without warranty of any kind.

Use of this project is at the user's own risk. The maintainers are not responsible for account actions, data loss, corrupted files, incompatibilities, game updates, broken mods, or any other consequences arising from use of this project.
