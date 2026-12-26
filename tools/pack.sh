#!/usr/bin/env bash
# Makes the setup, the portable program and the update packages of a published build:
#   bash tools/pack.sh <version> <published folder> <notes.md> <output folder>
# The id is also the folder the program is installed in, under %LOCALAPPDATA%. It must not be "DiGii Terrain Studio":
# there lie the settings and safety copies, and uninstalling clears its own folder.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet tool restore > /dev/null
dotnet vpk pack --packId DiGiiTerrainStudio --packVersion "$1" --packDir "$2" --mainExe DiGiiTerrainStudio.exe \
  --packTitle "DiGii Terrain Studio" --packAuthors DiGii --icon src/DiGii.TerrainStudio.App/Assets/icon.ico \
  --releaseNotes "$3" --shortcuts StartMenuRoot,Desktop --outputDir "$4"
