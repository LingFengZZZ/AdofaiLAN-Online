#!/usr/bin/env bash
# 构建 AdofaiLANOnline 并打包；加 install 参数会同步到游戏 Mods 目录
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
PROJ="$ROOT/src/AdofaiLANOnline/AdofaiLANOnline.csproj"
DIST="$ROOT/dist/AdofaiLANOnline"
GAME="E:/Steam/Steam/steamapps/common/A Dance of Fire and Ice"

dotnet build "$PROJ" -t:Rebuild -v q --nologo

VER=$(grep -o '"Version"[^,]*' "$ROOT/src/AdofaiLANOnline/Info.json" | head -1 | cut -d'"' -f4)
ZIP="$ROOT/dist/AdofaiLANOnline-$VER.zip"

cp "$ROOT/wallpaper2.png" "$DIST/wallpaper2.png"

rm -f "$ZIP"
(cd "$DIST" && zip -q "$ZIP" AdofaiLANOnline.dll Info.json wallpaper2.png)

echo "构建完成: $DIST"
echo "打包: $ZIP"

if [ "${1:-}" = "install" ]; then
  mkdir -p "$GAME/Mods/AdofaiLANOnline"
  cp "$DIST/AdofaiLANOnline.dll" "$DIST/Info.json" "$DIST/wallpaper2.png" "$GAME/Mods/AdofaiLANOnline/"
  rm -f "$GAME/Mods/AdofaiLANOnline"/*.cache
  echo "已安装到: $GAME/Mods/AdofaiLANOnline"
fi
