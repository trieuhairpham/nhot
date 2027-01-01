#!/usr/bin/env bash
# Kiểm tra, đóng bộ cài và đặt vào tai-ve. Cần .NET 10 SDK, NSIS, python3.
set -euo pipefail
cd "$(dirname "$0")/.."
ver=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
out=$(mktemp -d); trap 'rm -rf "$out"' EXIT
dotnet test tests/Nhot.Tests
dotnet publish src/Nhot -c Release --no-self-contained -p:EnableWindowsTargeting=true -o "$out"
find "$out" -maxdepth 1 \( -name '*.pdb' -o -name 'Microsoft.Web*.xml' -o -name 'Microsoft.Web*WinForms.dll' \) -delete
mkdir -p tai-ve
(cd installer && makensis -V2 -DSMALL -DVER="$ver" -DAPP="$out" -DOUT="$PWD/../tai-ve/NhotSetup.exe" Nhot.nsi)
python3 - "$ver" <<'PY'
import hashlib, json, re, sys, zipfile
exe = open('tai-ve/NhotSetup.exe', 'rb').read()
with zipfile.ZipFile('tai-ve/NhotSetup.zip', 'w', zipfile.ZIP_DEFLATED) as z: z.writestr('NhotSetup.exe', exe)
json.dump({'version': sys.argv[1], 'sha256': hashlib.sha256(exe).hexdigest()}, open('tai-ve/ban-moi.json', 'w'))
s = open('README.md', encoding='utf-8').read()
open('README.md', 'w', encoding='utf-8').write(re.sub(r'Tải nhot [\d.]+ cho', f'Tải nhot {sys.argv[1]} cho', s))
PY
echo "Xong bản $ver"
