# game/data

Exported builds need `data/` under `res://`. During development `ContentLoader` walks up from
the Godot project and finds the repository's `data/` directory, so this folder can stay empty.

Before an export, `tools/release.ps1` copies `data/` here (or you can symlink it):

    Windows:  mklink /J game\data ..\data
    Linux:    ln -s ../data game/data
