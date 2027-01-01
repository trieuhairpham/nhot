#!/usr/bin/env bash
# Kiểm tra, đóng bộ cài và đặt vào tai-ve. Cần .NET 10 SDK, NSIS, python3.
set -euo pipefail
cd "$(dirname "$0")/.."
ver=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
out=$(mktemp -d); trap 'rm -rf "$out"' EXIT
dotnet test tests/nhot.tests
dotnet publish src/nhot -c Release --no-self-contained -p:EnableWindowsTargeting=true -o "$out"
find "$out" -maxdepth 1 \( -name '*.pdb' -o -name 'Microsoft.Web*.xml' -o -name 'Microsoft.Web*WinForms.dll' \) -delete
mkdir -p tai-ve
(cd installer && makensis -V2 -DSMALL -DVER="$ver" -DAPP="$out" -DOUT="$PWD/../tai-ve/nhot-setup.exe" nhot.nsi)
python3 - "$ver" <<'PY'
import hashlib, json, sys, zipfile
exe = open('tai-ve/nhot-setup.exe', 'rb').read()
with zipfile.ZipFile('tai-ve/nhot-setup.zip', 'w', zipfile.ZIP_DEFLATED) as z: z.writestr('nhot-setup.exe', exe)
json.dump({'version': sys.argv[1], 'sha256': hashlib.sha256(exe).hexdigest()}, open('tai-ve/update.json', 'w'))
PY
echo "Xong bản $ver. Đăng ba file trong tai-ve lên mục Releases."
