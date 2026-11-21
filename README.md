# Importer for Mixamo animations

Folder-based Unity importer that wires Mixamo FBX animations to the correct humanoid avatar automatically.

## How it works

FBX files dropped into a configured folder are imported with the Humanoid rig, retargeted onto that folder's avatar, and their default `mixamo.com` clip is renamed to the FBX file name. Static (non-animated) FBX files are left untouched.

## Usage

1. Create the settings asset: **Assets > Create > Cayaware > Mixamo Importer > Settings**.
2. Add one or more folders and assign a humanoid avatar to each.
3. Drop Mixamo FBX files into those folders — that's it.

Entries can be nested: the deepest matching folder wins, so `Assets/Characters/Props` can override `Assets/Characters`. A folder entry without an avatar leaves rig settings untouched.

## License

MIT — see [LICENSE.md](https://github.com/zurfer/mixamo_importer/LICENSE.md).
