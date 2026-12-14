#!/usr/bin/env python3
"""Decrypt a JinYongX mod data file in the `!@<base64>#<crc32>` format.

The wanqian 3.96 pack encrypts its Scripts/*.xml and lua/*.lua with a key that
is derived at runtime as:

    key = UTF8((str(cRC) + Base64(UTF8(hex(MD5(<persistentDataPath>/modcache/<modkey>.xml))[:32])))[:32])

where cRC comes from a CRC32 of a response served by rz.protect-file.com
(now offline).  Once the 32 byte key is known, this script finds the exact
cipher mode by brute-forcing the plausible variants and validating against the
CRC32 trailer that every file carries in clear text.

Usage:
    python decrypt_modfile.py <encrypted-file> --key 'THE32CHARKEY' [-o out]
    python decrypt_modfile.py <encrypted-file> --key-hex 00112233...
    python decrypt_modfile.py <encrypted-file> --materials modcache/wanqian.xml --crc 1234567890
"""
from __future__ import annotations

import argparse
import base64
import hashlib
import os
import sys
import zlib
from typing import Iterable

try:
    from Crypto.Cipher import AES, DES3, DES
except ImportError:  # pragma: no cover
    sys.exit("pycryptodome required: py -3 -m pip install pycryptodome")


MAGIC = b"!@"


def load_container(path: str) -> tuple[bytes, int]:
    """Split `!@<base64>#<crc32>` into (ciphertext, crc32)."""
    raw = open(path, "rb").read()
    if not raw.startswith(MAGIC):
        raise ValueError(f"{path}: missing '!@' header (not an encrypted mod file)")
    body = raw[2:]
    sep = body.rindex(b"#")
    payload, tail = body[:sep], body[sep + 1:]
    try:
        crc = int(tail.decode("ascii"))
    except ValueError:
        raise ValueError(f"{path}: bad CRC32 trailer {tail!r}")
    return base64.b64decode(payload), crc


def derive_key(materials_path: str, crc_prefix: str | int) -> bytes:
    """Reproduce SaveManager.<material hash> + F_200d key derivation."""
    meta = open(materials_path, "rb").read()
    hex_digest = hashlib.md5(meta).hexdigest()[:32]
    b64hex = base64.b64encode(hex_digest.encode()).decode()
    return (str(crc_prefix) + b64hex)[:32].encode()


def candidate_keys(key: bytes) -> Iterable[tuple[str, bytes]]:
    yield "raw", key
    yield "md5(raw)", hashlib.md5(key).digest()
    yield "sha256(raw)[:32]", hashlib.sha256(key).digest()[:32]
    yield "md5(hex(md5(raw)))", hashlib.md5(hashlib.md5(key).hexdigest().encode()).digest()
    try:
        yield "b64decode(raw)", base64.b64decode(key, validate=True)
    except Exception:
        pass
    try:
        yield "unhex(raw)", bytes.fromhex(key.decode("ascii"))
    except Exception:
        pass


def iv_variants(key: bytes, ct: bytes) -> Iterable[tuple[str, bytes | None]]:
    yield "ECB", None
    if len(key) >= 16:
        yield "CBC/zero", b"\x00" * 16
        yield "CBC/key[:16]", key[:16]
        yield "CBC/md5(key)", hashlib.md5(key).digest()
    if len(key) >= 32:
        yield "CBC/key[:16]+rev(ct[-16:])", key[:16] + ct[-16:][::-1]
        # F_200d builds the IV as KEYCACHE with its last 6 bytes replaced by the
        # reversed ciphertext tail, which is what the trailer CRC sits behind.
        yield "CBC/key[:26]+rev(ct[-6:])", key[:26] + ct[-6:][::-1]
    if len(ct) >= 16:
        yield "CBC/ct[:16]", ct[:16]


def decrypt(key: bytes, iv: bytes | None, ct: bytes) -> bytes | None:
    n = len(key)
    try:
        if n == 32:
            c = AES.new(key, AES.MODE_ECB) if iv is None else AES.new(key, AES.MODE_CBC, iv)
        elif n == 24:
            k = DES3.adjust_key_parity(key)
            c = DES3.new(k, DES3.MODE_ECB) if iv is None else DES3.new(k, DES3.MODE_CBC, iv)
        elif n == 16:
            c = AES.new(key, AES.MODE_ECB) if iv is None else AES.new(key, AES.MODE_CBC, iv)
        elif n == 8:
            c = DES.new(key, DES.MODE_ECB) if iv is None else DES.new(key, DES.MODE_CBC, iv)
        else:
            return None
        out = c.decrypt(ct)
    except Exception:
        return None
    # strip PKCS7 when it is coherent
    if out and 1 <= out[-1] <= 16 and out.endswith(bytes([out[-1]]) * out[-1]):
        out = out[: -out[-1]]
    return out


def xor_stream(key: bytes, ct: bytes) -> bytes:
    return bytes(b ^ key[i % len(key)] for i, b in enumerate(ct))


def looks_like_plaintext(data: bytes) -> bool:
    if not data:
        return False
    head = data[:64].lstrip()
    return head[:1] in (b"<", b"-", b"l", b"f", b"s", b"r", b"g", b"e", b"i", b"d", b"p", b"b", b"c", b"r")


def try_all(ct: bytes, crc: int, keys: Iterable[tuple[str, bytes]]) -> list[tuple[str, bytes]]:
    found: list[tuple[str, bytes]] = []
    for kname, key in keys:
        if not key:
            continue
        for iname, iv in iv_variants(key, ct):
            out = decrypt(key, iv, ct)
            if out and zlib.crc32(out) == crc:
                found.append((f"{kname} | {iname} | crc32-verified", out))
                continue
            if out and looks_like_plaintext(out):
                found.append((f"{kname} | {iname} | header-heuristic", out))
        x = xor_stream(key, ct)
        if zlib.crc32(x) == crc:
            found.append((f"{kname} | xor-stream | crc32-verified", x))
        elif looks_like_plaintext(x):
            found.append((f"{kname} | xor-stream | header-heuristic", x))
    return found


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("file")
    ap.add_argument("--key", help="32-character key as literal ASCII")
    ap.add_argument("--key-hex", help="key as hex bytes")
    ap.add_argument("--materials", help="modcache/<key>.xml used for the key derivation")
    ap.add_argument("--crc", help="cRC prefix value (server response CRC32) for --materials mode")
    ap.add_argument("-o", "--out")
    args = ap.parse_args()

    ct, crc = load_container(args.file)
    print(f"ciphertext {len(ct)} bytes, trailer crc32 {crc}", file=sys.stderr)

    keys: list[tuple[str, bytes]] = []
    if args.materials and args.crc is not None:
        keys.append(("derived", derive_key(args.materials, args.crc)))
    if args.key:
        keys.append(("literal", args.key.encode()))
    if args.key_hex:
        keys.append(("hexarg", bytes.fromhex(args.key_hex)))
    if not keys:
        ap.error("provide --key / --key-hex / (--materials and --crc)")

    expanded: list[tuple[str, bytes]] = []
    for name, k in keys:
        for sub, kk in candidate_keys(k):
            expanded.append((f"{name}:{sub}", kk))

    results = try_all(ct, crc, expanded)
    if not results:
        print("no mode produced a verified plaintext", file=sys.stderr)
        return 2

    label, plain = results[0]
    print(f"decrypted via {label}", file=sys.stderr)
    out = args.out or (os.path.splitext(args.file)[0] + ".dec")
    with open(out, "wb") as fh:
        fh.write(plain)
    print(f"wrote {out} ({len(plain)} bytes)", file=sys.stderr)
    preview = plain[:200].decode("utf-8", "replace")
    print(preview)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
