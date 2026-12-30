#!/bin/bash
# ERASES a USB stick, formats it for Windows and copies the installer onto it.
#   sudo bash dist/make-usb.sh /dev/sdX
set -euo pipefail
DEV="${1:?Give the USB stick, for example /dev/sda}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SRC="$ROOT/dist/usb"
EXE="$ROOT/src/bin/Release/net48/DiscCopyHelper.exe"
[ -f "$EXE" ] || { echo "Build first: dotnet build src -c Release"; exit 1; }

[ "$(id -u)" = 0 ] || { echo "Run this with sudo."; exit 1; }
if [ "$(lsblk -dno TRAN "$DEV" | xargs)" != usb ] || [ "$(lsblk -dno RM "$DEV" | xargs)" != 1 ]; then
    echo "$DEV is not a removable USB drive. Nothing was changed."; exit 1
fi
lsblk -o NAME,SIZE,MODEL,LABEL "$DEV"
read -rp "ERASE everything on $DEV? Type yes: " answer
[ "$answer" = yes ] || exit 1

mkdir -p "$SRC/files"
cp "$ROOT/installer/INSTALL (double-click me).bat" "$ROOT/installer/READ ME.txt" "$SRC/"
cp "$ROOT/installer/install.ps1" "$EXE" "$SRC/files/"
rm -f "$SRC/files/report.config"
if [ -f "$ROOT/report.config" ]; then
    cp "$ROOT/report.config" "$SRC/files/"
    echo "This stick will set up reports (report.config, including its token)."
else
    echo "No report.config: the installed program will send nothing."
fi

for part in $(lsblk -lnpo NAME "$DEV"); do umount "$part" 2>/dev/null || true; done
wipefs -a "$DEV"
dd if=/dev/zero of="$DEV" bs=1M count=16 conv=fsync status=none
echo 'label: dos
start=2048, type=c' | sfdisk "$DEV"
udevadm settle
mkfs.vfat -F 32 -n DISCCOPY "${DEV}1"

mnt="$(mktemp -d)"
mount "${DEV}1" "$mnt"
cp -r "$SRC"/. "$mnt"/
sync
find "$mnt" -type f
umount "$mnt"
rmdir "$mnt"
echo "Done. You can unplug the stick."
