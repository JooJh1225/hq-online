# Builds dist/HQOnline-<version>.zip from build/ and loader/, and dist/SHA256SUMS-<version>.txt
# with the SHA-256 of every file in the zip and of the zip itself (put it in the release notes;
# the release workflow also adds hashes computed by GitHub).
# Usage: python tools/pack-release.py <version>
import hashlib, os, sys, zipfile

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
def sha(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 16), b''):
            h.update(chunk)
    return h.hexdigest()

sums = os.path.join(here, 'dist', 'SHA256SUMS-%s.txt' % ver)
with open(sums, 'w', newline='\n') as f:
    for src, name in files:
        f.write('%s  %s\n' % (sha(os.path.join(here, src)), name))
    f.write('%s  %s\n' % (sha(out), os.path.basename(out)))
print(out)
print(open(sums).read())
