# Third-party notices

The release zip contains one third-party component. The source in this repository does not.

## UnityDoorstop 4.6.0

- Files: `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`
- Author: NeighTools
- License: GNU Lesser General Public License v2.1
- Source: https://github.com/NeighTools/UnityDoorstop

`winhttp.dll` is the unmodified x64 build of UnityDoorstop 4.6.0. `doorstop_config.ini` is its
sample config with `target_assembly` set to `HQOnline\HQOnline.dll`.

## Not included

HQ Online compiles against the game's own libraries (Unity, PlayMaker, Rewired, Steamworks.NET)
from the user's installed copy of Hellish Quart. None of them are included here or in the release.
