"""Extract the plaintext TextAssets from 金庸群侠传X_Data/StreamingAssets/xml.

The bundle is a UnityWeb (LZMA) AssetBundle holding 23 TextAssets whose m_Script
is unencrypted XML. Usage:

    python extract_streaming_xml.py <path-to-StreamingAssets/xml> <outdir>
"""

import os
import sys


def main(argv):
    if len(argv) != 3:
        print(__doc__)
        return 2
    bundle, outdir = argv[1], argv[2]
    import UnityPy

    env = UnityPy.load(bundle)
    os.makedirs(outdir, exist_ok=True)
    count = 0
    for obj in env.objects:
        if obj.type.name != "TextAsset":
            continue
        data = obj.read()
        name = data.m_Name
        blob = getattr(data, "m_Script", None)
        if blob is None:
            blob = getattr(data, "script", b"")
        if isinstance(blob, str):
            blob = blob.encode("utf-8")
        else:
            blob = bytes(blob)
        with open(os.path.join(outdir, name + ".xml"), "wb") as fh:
            fh.write(blob)
        print("%-24s %8d" % (name, len(blob)))
        count += 1
    print("extracted %d TextAssets" % count)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
