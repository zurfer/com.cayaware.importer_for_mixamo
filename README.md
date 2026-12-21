# Importer for Mixamo animations

Folder-based importer for Unity that wires FBX animations from Mixamo.com to the correct humanoid avatar automatically.

## How it works

FBX files dropped into a configured folder are imported with the Humanoid rig, retargeted onto that folder's avatar, and their default `mixamo.com` clip is renamed to the FBX file name. Static (non-animated) FBX files are left untouched.

## Usage

1. Create the settings asset: **Assets > Create > Cayaware > Importer for Mixamo > Settings**.
2. Add one or more folders and assign a humanoid avatar to each.
3. Drop Mixamo FBX files into those folders — that's it.

Entries can be nested: the deepest matching folder wins, so `Assets/Characters/Props` can override `Assets/Characters`. A folder entry without an avatar leaves rig settings untouched.

## Trademarks & Non‑Affiliation
This project is an independent tool and is not affiliated with, endorsed by, or sponsored by Unity Technologies or Adobe Inc. “Unity” and the Unity logo are registered trademarks of Unity Technologies or its subsidiaries. “Mixamo” and “Adobe” are trademarks of Adobe Inc. These names are used here only descriptively, to identify compatibility with Unity and to refer to the Mixamo service. All other product names and trademarks are the property of their respective owners.

## License

MIT — see [LICENSE.md](https://github.com/zurfer/mixamo_importer/LICENSE.md).
