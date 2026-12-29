#!/usr/bin/env bash
set -euo pipefail
stage=$1 dist=$2 name=$3 version=$4 rid=$5
work=$(dirname "$stage")
root=$work/root
app=/opt/v2rayn-qol-ru
arch=$(dpkg --print-architecture)
case "$rid:$arch" in
    linux-x64:amd64|linux-arm64:arm64) ;;
    *) exit 1 ;;
esac
mkdir -p "$root/opt" "$root/usr/share/applications"
cp -a "$stage" "$root$app"
touch "$root$app/NotStoreConfigHere.txt"
desktop=$root/usr/share/applications/v2rayn-qol-ru.desktop
cat > "$desktop" <<EOF
[Desktop Entry]
Name=v2rayN QoL RU
Type=Application
Exec=$app/v2rayN
Icon=$app/v2rayN.png
Categories=Network;
EOF
desktop-file-validate "$desktop"
build=${GITHUB_RUN_NUMBER}.${GITHUB_RUN_ATTEMPT}
mkdir -p "$work/rpm"
cat > "$work/package.spec" <<EOF
%global __os_install_post %{nil}
%global _build_id_links none
Name: v2rayn-qol-ru
Version: $version
Release: 0.qol.$build
Summary: v2rayN QoL RU Desktop candidate
License: GPL-3.0-or-later
%description
Experimental self-contained Avalonia desktop client.
%install
mkdir -p "%{buildroot}"
cp -a "$root/." "%{buildroot}/"
%files
$app
/usr/share/applications/v2rayn-qol-ru.desktop
EOF
rpmbuild --define "_topdir $work/rpm" -bb "$work/package.spec"
mv "$work"/rpm/RPMS/*/*.rpm "$dist/$name.rpm"
mkdir "$root/DEBIAN"
cat > "$root/DEBIAN/control" <<EOF
Package: v2rayn-qol-ru
Version: $version-0qol.$build
Architecture: $arch
Maintainer: YpominaI <154818471+YpominaI@users.noreply.github.com>
Depends: libc6, libgcc-s1, libstdc++6, zlib1g, libfontconfig1, libx11-6, libice6, libsm6, libxext6, libxrandr2, libxi6, libxcursor1, libssl3, libicu74 | libicu76 | libicu72
Description: v2rayN QoL RU Desktop candidate
EOF
dpkg-deb --root-owner-group -Zgzip -z2 --build "$root" "$dist/$name.deb"
dpkg-deb -x "$dist/$name.deb" "$work/deb"
mkdir "$work/unrpm"
(cd "$work/unrpm" && rpm2cpio "$dist/$name.rpm" | cpio -idm)
diff -qr "$work/deb" "$work/unrpm"
unzip -q "$dist/$name.zip" -d "$work/portable"
for dir in "$work/deb$app" "$work/unrpm$app" "$work/portable"; do
    test -x "$dir/v2rayN"
    diff -qr --exclude=NotStoreConfigHere.txt "$stage" "$dir"
    "$dir/bin/sing_box/sing-box" version
done
