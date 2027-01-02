#!/bin/sh
# Installs for the current user only (no root). ./install.sh --uninstall removes it again.
set -eu
id=app.hallastats.ReplayUploader
here=$(cd "$(dirname "$0")" && pwd)
data=${XDG_DATA_HOME:-$HOME/.local/share}
conf=${XDG_CONFIG_HOME:-$HOME/.config}
bin=$HOME/.local/bin/hallastats-uploader

# stop a copy that is running (it only watches a folder, nothing is lost)
pkill -u "$(id -u)" -f "^$bin" 2>/dev/null || true

if [ "${1:-}" = "--uninstall" ]; then
  rm -f "$bin" "$data/applications/$id.desktop" "$data/icons/hicolor/128x128/apps/$id.png" "$conf/autostart/$id.desktop"
  echo "Removed. Your settings and token are still in $conf/HallaStatsUploader; delete that folder too if you want."
  exit 0
fi

mkdir -p "$HOME/.local/bin" "$data/applications" "$data/icons/hicolor/128x128/apps"
install -m 755 "$here/hallastats-uploader" "$bin"
install -m 644 "$here/hallastats-uploader.png" "$data/icons/hicolor/128x128/apps/$id.png"
cat > "$data/applications/$id.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=HallaStats Replay Uploader
Comment=Uploads new Brawlhalla replays to HallaStats
Exec="$bin"
Icon=$id
Terminal=false
Categories=Game;
EOF
echo "Installed. Open \"HallaStats Replay Uploader\" from your app menu, or run: $bin"
