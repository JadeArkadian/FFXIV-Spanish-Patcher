# Notice

## Unofficial Project

FFXIV en Español is an unofficial fan-made localization plugin for Dalamud. This notice covers
the plugin and the source code published in this repository.

This project is not affiliated with, endorsed by, sponsored by, approved by, or supported by Square Enix.

Final Fantasy XIV, FFXIV, Square Enix, and all related names, trademarks, logos, text, assets, characters, locations, and other intellectual property are the property of their respective owners.

## No Game File Redistribution

This project does not include, distribute, sell, or provide Final Fantasy XIV game files.

The plugin is intended to operate only on a user's own local Final Fantasy XIV installation.

The optional translated textures are artwork recreated by this project, not game files, and are
hosted in a separate repository; see "Translated Textures" below.

The project does not provide access to Final Fantasy XIV, does not bypass game ownership, does not bypass subscriptions, does not bypass authentication, and does not bypass any licensing restrictions.

## No Modification of the Original Installation

The plugin shows the translation by changing the game's texts and textures in memory while the
game is running. It does not modify or replace the original Final Fantasy XIV installation files.
The files it prepares or downloads are kept in the plugin's own configuration folder.

Users are responsible for understanding and complying with the terms, rules, and policies that apply to their own use of Final Fantasy XIV and any third-party modding tools.

## Source Code License

Copyright (C) 2027 Jade Arkadian and contributors

The source code of this project is licensed under the GNU Affero General Public License, version 3
(AGPL-3.0-only). The full text is in `LICENSE.md`. It covers the application source code, build
scripts and project files, unless a file or directory explicitly states otherwise.

Versions up to and including v0.7.4 were published under the MIT License and remain available under
it. Code from those versions is still present in this one; its notice is at the end of this file.

## Localization Data

Original Spanish translations, glossaries, terminology choices, localization notes, and other linguistic assets authored for this project belong to their respective authors unless explicitly stated otherwise.

Unless a specific file or directory states otherwise, the AGPL-3.0 license in this repository applies only to the source code and not to localization data, translation files, glossaries, extracted game text, generated mod packages, or other non-code assets.
The translation data embedded in the plugin is separate data that the program reads, not part of its source code.

## Translated Textures

Translated textures are optional and disabled by default. They are not included in the plugin:
when the user enables them, they are downloaded from a separate data repository,
[FFXIV-Spanish-Textures](https://github.com/JadeArkadian/FFXIV-Spanish-Textures), and stored in a
local cache that the user can empty at any time. That repository carries its own notice.

The textures are recreations made by this project so that labels the game draws as images can be
shown in Spanish. They are not covered by the license of the source code and are not published under any open
license. The names, logos and design elements they recreate remain the property of Square Enix.
Rights holders can request removal by opening an issue in that repository.

## Third-Party Tools and Dependencies

This project may interoperate with third-party tools or libraries. Those tools and libraries remain subject to their own licenses, terms, and notices.

Mention of third-party projects does not imply endorsement by their authors or maintainers.

The plugin package includes Markdig (BSD 2-Clause License), ZstdSharp.Port (MIT License),
CommunityToolkit.HighPerformance (MIT License) and BCnEncoder.Net (MIT License or Unlicense).
Their license texts are in `THIRD-PARTY-LICENSES.txt`, inside the package.
Lumina and Lumina.Excel are provided by Dalamud and are not included. These and other
development dependencies remain subject to their respective licenses and copyright notices.

The plugin is built with Dalamud.NET.Sdk (MIT License) and DalamudPackager (EUPL-1.2). Both are
build-time tools and are not redistributed. At runtime the plugin is loaded by Dalamud. It uses
Penumbra's public IPC interface only to remove the mod that earlier versions of this project
installed. No Dalamud or Penumbra source code or binaries are included in this repository or in
the plugin package; both remain subject to their own licenses.

## No Warranty

This project is provided without warranty of any kind.

Use of this project is at the user's own risk. The maintainers are not responsible for account actions, data loss, corrupted files, incompatibilities, game updates, broken mods, or any other consequences arising from use of this project.

## MIT License (code published up to v0.7.4)

Copyright (c) 2026 Jade Arkadian

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files covered by this license
(the "Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish, distribute,
sublicense, and/or sell copies of the Software, and to permit persons to whom
the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE, NON-INFRINGEMENT, AND ANY CLAIM, DAMAGES OR
OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
IN THE SOFTWARE.
