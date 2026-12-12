"""Decrypt gamedata/install.lst from the 万千群侠传 PC bundle.

Format: "<CRC16>@<base64>" where base64 decodes to
3DES-ECB-PKCS7 ciphertext with K1=K2=K3=MD5("$t611@mods").

The leading CRC16 (JyGame's CRC16_C over the plaintext) is only checked by the
client; this script prints it for reference and writes the plaintext.

    python decrypt_install_lst.py <install.lst> <out.txt>
"""

import base64
import hashlib
import sys

from Crypto.Cipher import DES3

KEY_TEXT = b"$t611@mods"


def main(argv):
    if len(argv) != 3:
        print(__doc__)
        return 2
    src, dst = argv[1], argv[2]
    raw = open(src, "rb").read().strip()
    head, _, payload = raw.partition(b"@")
    digest = hashlib.md5(KEY_TEXT).digest()
    key = digest[:8] + digest[8:16] + digest[:8]
    cipher = DES3.new(key, DES3.MODE_ECB)
    plain = cipher.decrypt(base64.b64decode(payload))
    if plain:
        pad = plain[-1]
        if 0 < pad <= 8 and plain[-pad:] == bytes([pad]) * pad:
            plain = plain[:-pad]
    with open(dst, "wb") as fh:
        fh.write(plain)
    print("crc16 field: %s" % head.decode("ascii", "replace"))
    print("plaintext   : %d bytes -> %s" % (len(plain), dst))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
