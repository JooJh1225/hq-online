# Builds dist/HQOnline-<version>.zip from build/ and loader/.
# Usage: python tools/pack-release.py <version>
import os, sys, zipfile

here = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ver = sys.argv[1]
os.makedirs(os.path.join(here, 'dist'), exist_ok=True)
out = os.path.join(here, 'dist', 'HQOnline-%s.zip' % ver)
files = [
    ('loader/winhttp.dll', 'winhttp.dll'),
    ('loader/doorstop_config.ini', 'doorstop_config.ini'),
    ('loader/.doorstop_version', '.doorstop_version'),
    ('build/HQOnline.dll', 'HQOnline/HQOnline.dll'),
    ('build/HQOnline.pdb', 'HQOnline/HQOnline.pdb'),
    ('docs/README-install.txt', 'README-HQOnline.txt'),
    ('LICENSE', 'HQOnline/LICENSE.txt'),
    ('NOTICE.md', 'HQOnline/NOTICE.txt'),
    ('THIRD-PARTY-NOTICES.md', 'HQOnline/THIRD-PARTY-NOTICES.txt'),
]
missing = [s for s, _ in files if not os.path.exists(os.path.join(here, s))]
if missing:
    sys.exit('missing: ' + ', '.join(missing))
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    for src, name in files:
        z.write(os.path.join(here, src), name)
print(out)
