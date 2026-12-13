from __future__ import annotations

import argparse
import base64
import hashlib
import struct
import xml.etree.ElementTree as ET
from pathlib import Path

from Crypto.Cipher import AES

HIRAGANA_CRYPT64_TOKEN = (
    "ぽぺぷぴぱべぶびばでづぢだぞずじざごげぐをわろれるりらよやもめむみまほへふひはのねぬになとてつちたそせすしさこけくきかおえういあ"
)
HIRAGANA_DEC_MAP = {ch: idx for idx, ch in enumerate(HIRAGANA_CRYPT64_TOKEN)}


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
        v0 = HIRAGANA_DEC_MAP[s[i]]
        v1 = HIRAGANA_DEC_MAP[s[i + 1]]
        out.append(((v0 << 2) | (v1 >> 4)) & 0xFF)
    elif rem == 3:
        v0 = HIRAGANA_DEC_MAP[s[i]]
        v1 = HIRAGANA_DEC_MAP[s[i + 1]]
        v2 = HIRAGANA_DEC_MAP[s[i + 2]]
        out.append(((v0 << 2) | (v1 >> 4)) & 0xFF)
        out.append((((v1 & 0x0F) << 4) | (v2 >> 2)) & 0xFF)
    elif rem == 1:
        raise ValueError(f"Invalid Crypt64 remainder 1 (len={n})")
    return bytes(out)


def derive_aes_key_iv(arr32: bytes) -> tuple[bytes, bytes]:
    if len(arr32) < 32:
        raise ValueError("Key material must be at least 32 bytes")
    arr = arr32[:32]
    iv = arr[:16]
    key = bytes(arr[i] for i in range(32) if (i + 1) % 4 != 0)  # 24 bytes -> AES-192-CBC
    return key, iv


def decrypt_secure_payload(raw_text: str, key: bytes, iv: bytes, *, use_hiragana_crypt64: bool) -> str:
    raw = raw_text.strip()
    if not raw.startswith("!@"):
        return raw
    part0 = raw.rsplit("#", 1)[0] if "#" in raw else raw
    ct = base64.b64decode(part0[2:])
    dec = AES.new(key, AES.MODE_CBC, iv).decrypt(ct)
    pad = dec[-1]
    if 1 <= pad <= 16 and dec[-pad:] == bytes([pad]) * pad:
        dec = dec[:-pad]
    inner = dec.decode("utf-8")
    if use_hiragana_crypt64:
        return crypt64_decode(inner).decode("utf-8-sig")
    return inner


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Decrypt Wanqian 3.96 Scripts/*.xml and Animations/animations.xml."
    )
    parser.add_argument("modcache_dir", help="Path to gamedata/modcache directory (containing wanqian.xml & wanqian/)")
    parser.add_argument("output_dir", help="Output directory for decrypted XML files")
    args = parser.parse_args()

    modcache = Path(args.modcache_dir).resolve()
    wanqian_xml = modcache / "wanqian.xml"
    wanqian_dir = modcache / "wanqian"
    out_dir = Path(args.output_dir).resolve()
    out_xml_dir = out_dir / "xml"
    out_xml_dir.mkdir(parents=True, exist_ok=True)

    md5_hex = hashlib.md5(wanqian_xml.read_bytes()).hexdigest()
    key_up, iv_up = derive_aes_key_iv(md5_hex.upper().encode("utf-8"))
    key_low, iv_low = derive_aes_key_iv(md5_hex.lower().encode("utf-8"))

    scripts_dir = wanqian_dir / "Scripts"
    ok_count = 0
    for xml_path in sorted(scripts_dir.glob("*.xml")):
        plain = decrypt_secure_payload(
            xml_path.read_text(encoding="utf-8", errors="replace"),
            key_up,
            iv_up,
            use_hiragana_crypt64=True,
        )
        ET.fromstring(plain)
        (out_xml_dir / xml_path.name).write_text(plain, encoding="utf-8")
        ok_count += 1
    print(f"Decrypted Scripts/*.xml: {ok_count} files -> {out_xml_dir}")

    anim_path = wanqian_dir / "Animations" / "animations.xml"
    if anim_path.exists():
        anim_plain = decrypt_secure_payload(
            anim_path.read_text(encoding="utf-8", errors="replace"),
            key_low,
            iv_low,
            use_hiragana_crypt64=False,
        )
        ET.fromstring(anim_plain)
        (out_dir / "animations.xml").write_text(anim_plain, encoding="utf-8")
        print(f"Decrypted Animations/animations.xml -> {out_dir / 'animations.xml'}")


if __name__ == "__main__":
    main()
