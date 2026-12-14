from __future__ import annotations

import argparse
import base64
import hashlib
import struct
import urllib.request
import xml.etree.ElementTree as ET
from pathlib import Path

from Crypto.Cipher import AES

HIRAGANA_CRYPT64_TOKEN = (
    "ぽぺぷぴぱべぶびばでづぢだぞずじざごげぐをわろれるりらよやもめむみまほへふひはのねぬになとてつちたそせすしさこけくきかおえういあ"
)
HIRAGANA_DEC_MAP = {ch: idx for idx, ch in enumerate(HIRAGANA_CRYPT64_TOKEN)}

# Known server-derived constants for Wanqian 3.96 (wxssws.com):
# - Home page CRC32 (init=0xFFFFFFFF over Base64(UTF8(http://www.wxssws.com))) = 3224179375
# - Script key text3 (from http://www.wxssws.com/wanqian/scripts/2564620839.htm) = 9f0825e54601ae0c6d4cbf7ae28d11dc
DEFAULT_HOME_CRC = "3224179375"
DEFAULT_TEXT3 = "9f0825e54601ae0c6d4cbf7ae28d11dc"


def crypt64_decode(text: str) -> bytes:
    s = text.strip()
    out = bytearray()
    n = len(s)
    i = 0
    while i + 4 <= n:
        v0 = HIRAGANA_DEC_MAP[s[i]]
        v1 = HIRAGANA_DEC_MAP[s[i + 1]]
        v2 = HIRAGANA_DEC_MAP[s[i + 2]]
        v3 = HIRAGANA_DEC_MAP[s[i + 3]]
        out.append(((v0 << 2) | (v1 >> 4)) & 0xFF)
        out.append((((v1 & 0x0F) << 4) | (v2 >> 2)) & 0xFF)
        out.append((((v2 & 0x03) << 6) | v3) & 0xFF)
        i += 4
    rem = n - i
    if rem == 2:
        out.append(((HIRAGANA_DEC_MAP[s[i]] << 2) | (HIRAGANA_DEC_MAP[s[i + 1]] >> 4)) & 0xFF)
    elif rem == 3:
        out.append(((HIRAGANA_DEC_MAP[s[i]] << 2) | (HIRAGANA_DEC_MAP[s[i + 1]] >> 4)) & 0xFF)
        out.append((((HIRAGANA_DEC_MAP[s[i + 1]] & 0x0F) << 4) | (HIRAGANA_DEC_MAP[s[i + 2]] >> 2)) & 0xFF)
    return bytes(out)


def load_crc_table(assembly_dll: Path) -> tuple[int, ...]:
    with assembly_dll.open("rb") as fh:
        fh.seek(0xE9B0)
        return struct.unpack("<256I", fh.read(1024))


def jy_crc32_ff(data: bytes, table: tuple[int, ...]) -> int:
    crc = 0xFFFFFFFF
    for b in data:
        crc = ((crc << 8) & 0xFFFFFFFF) ^ table[((crc >> 24) ^ b) & 0xFF]
    return crc


def derive_lua_key_iv(home_crc: str, text3: str) -> tuple[bytes, bytes, bytes]:
    t3_b64_low = base64.b64encode(text3.encode("utf-8")).decode("ascii").lower()
    arr3 = (home_crc + t3_b64_low).encode("utf-8")[:32]
    key = bytes(arr3[i] for i in range(32) if (i + 1) % 4 != 0)
    iv = arr3[:16]
    return arr3, key, iv


def main() -> None:
    parser = argparse.ArgumentParser(description="Decrypt Wanqian 3.96 gamedata/modcache/wanqian/lua/*.lua files.")
    parser.add_argument("lua_dir", help="Path to gamedata/modcache/wanqian/lua directory")
    parser.add_argument("output_dir", help="Output directory for plaintext Lua scripts")
    parser.add_argument("--home-crc", default=DEFAULT_HOME_CRC, help="CRC32 of Base64(home page)")
    parser.add_argument("--text3", default=DEFAULT_TEXT3, help="32-char lowercase key from scripts/<crc>.htm")
    parser.add_argument("--assembly-dll", default="", help="Optional Assembly-CSharp.dll for CRC32 verification")
    args = parser.parse_args()

    lua_dir = Path(args.lua_dir).resolve()
    out_dir = Path(args.output_dir).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    crc_table = load_crc_table(Path(args.assembly_dll)) if args.assembly_dll else None

    arr3, key, iv = derive_lua_key_iv(args.home_crc, args.text3)
    count = 0
    for p in sorted(lua_dir.iterdir()):
        if not p.is_file():
            continue
        raw = p.read_text(encoding="utf-8", errors="replace").strip()
        if raw.startswith("!@"):
            part0, part1 = raw.rsplit("#", 1)
            if crc_table is not None:
                suf = part0[-6:][::-1].encode("latin1")
                if jy_crc32_ff(arr3 + suf, crc_table) != int(part1):
                    raise ValueError(f"CRC mismatch on {p.name}")
            ct = base64.b64decode(part0[2:])
            dec = AES.new(key, AES.MODE_CBC, iv).decrypt(ct)
            pad = dec[-1]
            if 1 <= pad <= 16 and dec[-pad:] == bytes([pad]) * pad:
                dec = dec[:-pad]
            plain = crypt64_decode(dec.decode("utf-8")).decode("utf-8-sig")
        else:
            plain = raw
        (out_dir / p.name).write_text(plain, encoding="utf-8")
        count += 1
    print(f"Decrypted {count} Lua files -> {out_dir}")


if __name__ == "__main__":
    main()
