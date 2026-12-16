#!/bin/sh
# Installs Flick from the unpacked release folder. Copies files; downloads nothing and changes nothing outside PREFIX.
#
#   sudo ./install.sh [PREFIX]      install under PREFIX (default /usr/local)
#   sudo ./install.sh --uninstall [PREFIX]
#
# Under PREFIX: bin/flick, share/applications/flick.desktop, share/icons/hicolor/scalable/apps/flick.svg, and the licence
# notices from licenses/ in share/doc/flick.
set -eu

uninstall=0
if [ "${1:-}" = "--uninstall" ]; then
    uninstall=1
    shift
fi
prefix=${1:-/usr/local}
here=$(cd "$(dirname "$0")" && pwd)

if [ "$(id -u)" -ne 0 ]; then
    echo "install.sh: run it as root, for example: sudo $0" >&2
    exit 1
fi

bin="$prefix/bin/flick"
desktop="$prefix/share/applications/flick.desktop"
icon="$prefix/share/icons/hicolor/scalable/apps/flick.svg"
doc="$prefix/share/doc/flick"

if [ "$uninstall" -eq 1 ]; then
    rm -f "$bin" "$desktop" "$icon"
    rm -rf "$doc"
    echo "Removed: $bin $desktop $icon $doc"
    echo "Left alone: your settings in ~/.config/flick."
    exit 0
fi

install -D -m 755 "$here/flick" "$bin"
install -D -m 644 "$here/flick.desktop" "$desktop"
install -D -m 644 "$here/flick.svg" "$icon"
install -d -m 755 "$doc"
install -m 644 "$here"/licenses/* "$doc/"

echo "Installed: $bin $desktop $icon $doc"
echo
echo "Next: start Flick from your launcher, or run: flick"
echo "The default hotkey is Ctrl+Alt+Space on X11. On Wayland there is no global hotkey Flick can grab: bind the command"
echo "\"flick --toggle\" to a key in your desktop's keyboard settings."
echo "On GNOME, install the AppIndicator extension to see the tray icon."
echo "Snip uses optional tools from your distribution, none bundled: tesseract (Copy text, Text to AI), ffmpeg on X11 or"
echo "GStreamer with PipeWire on Wayland (Record), xclip or wl-copy (images to the clipboard), pactl (system sound)."
