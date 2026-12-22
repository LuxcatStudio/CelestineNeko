#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
arch=${1:-$(dpkg --print-architecture)}
case "$arch" in
    amd64) rid=linux-x64; triplet=x86_64-linux-gnu ;;
    arm64) rid=linux-arm64; triplet=aarch64-linux-gnu ;;
    *) echo "Expected amd64 or arm64" >&2; exit 2 ;;
esac
version=${2:-$(dotnet msbuild CelestineNeko.csproj -getProperty:Version -nologo)}
dpkg --validate-version "$version"
[[ $version =~ ^[0-9][0-9A-Za-z.+~-]*$ ]] || exit 2
mkdir -p artifacts
stage=$(mktemp -d)
trap 'rm -rf -- "$stage"' EXIT
root=$stage/pkg
app=$root/usr/lib/celestineneko
doc=$root/usr/share/doc/celestineneko
install -d "$root/DEBIAN" "$app" "$doc" "$root/usr/bin"
dotnet publish CelestineNeko.csproj -c Release -r "$rid" --self-contained true \
    -p:DebugType=None -o "$app"
# A fresh publish must not contain local config, user data or debug symbols.
if find "$app" \( -name 'config.json' -o -name '*.db' -o -name '*.pdb' \) | grep -q .; then
    echo 'Unexpected file in publish output' >&2; exit 1
fi
chmod 755 "$app/CelestineNeko"
ln -s ../lib/celestineneko/CelestineNeko "$root/usr/bin/celestineneko"
# VoiceNext loads unversioned names; use the runtime libraries, not -dev packages.
ln -s "/usr/lib/$triplet/libopus.so.0" "$app/libopus.so"
ln -s "/usr/lib/$triplet/libsodium.so.23" "$app/libsodium.so"
install -Dm600 config.example.json "$root/etc/celestineneko/config.json"
echo /etc/celestineneko/config.json > "$root/DEBIAN/conffiles"
install -Dm644 packaging/celestineneko.service "$root/usr/lib/systemd/system/celestineneko.service"
install -m644 LICENSE "$doc/copyright"
install -m644 README.md "$doc/README.md"
install -m755 packaging/{postinst,prerm,postrm} "$root/DEBIAN/"
sed -e "s/@ARCH@/$arch/" -e "s/@VERSION@/$version/" packaging/control.in > "$root/DEBIAN/control"
file="celestineneko_${version}_${arch}.deb"
dpkg-deb --root-owner-group -Zxz -z6 --build "$root" "artifacts/$file"
(cd artifacts && sha256sum "$file" > "$file.sha256")
