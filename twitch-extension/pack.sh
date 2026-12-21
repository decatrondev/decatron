#!/usr/bin/env bash
# Arma el .zip que se sube a la consola de Twitch (Files → Upload): solo los archivos de src, en la raíz del zip.
set -euo pipefail
cd "$(dirname "$0")/src"
out="${1:-/tmp/decatron-twitch-extension.zip}"
python3 - "$out" <<'PY'
import glob, os, sys, zipfile
with zipfile.ZipFile(sys.argv[1], "w", zipfile.ZIP_DEFLATED) as z:
    for name in sorted(glob.glob("*.html") + glob.glob("*.js") + glob.glob("*.css")):
        z.write(name)
print(sys.argv[1], os.path.getsize(sys.argv[1]), "bytes")
PY
