#!/bin/sh
# Builds dist-linux/HallaStats-Uploader-linux-x64.tar.gz: one native program, no .NET needed to run it.
# Needs the .NET 10 SDK, clang and zlib headers (Ubuntu: dotnet-sdk-10.0 dotnet-sdk-aot-10.0 clang zlib1g-dev).
# RID can be overridden: Ubuntu's own SDK builds offline with RID=ubuntu.24.04-x64. Extra arguments go to dotnet publish.
# The result needs the build machine's glibc or newer, so build on the oldest distribution you want to support.
set -eu
cd "$(dirname "$0")"
out=dist-linux/HallaStats-Uploader-linux-x64
rm -rf dist-linux
dotnet publish linux -c Release -r "${RID:-linux-x64}" -p:DebugType=none -p:StripSymbols=true -o dist-linux/publish "$@"
mkdir -p "$out"
cp dist-linux/publish/hallastats-uploader linux/hallastats-uploader.png linux/install.sh LICENSE "$out/"
chmod 755 "$out/install.sh" "$out/hallastats-uploader"
tar -C dist-linux --owner=0 --group=0 -czf "$out.tar.gz" HallaStats-Uploader-linux-x64
(cd dist-linux && sha256sum HallaStats-Uploader-linux-x64.tar.gz > SHA256SUMS.txt)
rm -rf dist-linux/publish
echo "Built $out.tar.gz"
