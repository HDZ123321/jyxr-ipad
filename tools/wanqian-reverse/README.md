# wanqian-reverse

从《金庸群侠传X 万千群侠传 3.96 PC 整合版》提取与解密数据的脚本集。
完整逆向结论与移植映射见 [`docs/wanqian-396-reverse.md`](../../docs/wanqian-396-reverse.md)。

## 依赖

```bash
pip install pycryptodome UnityPy
```

## 用法

### 1. 解密 MOD Scripts 与 Animations（已完整脱机破解）

```bash
python tools/wanqian-reverse/decrypt_wanqian.py \
  "<整合版>/gamedata/modcache" \
  out/wanqian_decrypted
```

将会一次性脱机解密并验证：
- `Scripts/*.xml` 全部 22 个加密脚本文件（使用 `MD5(wanqian.xml).ToUpper()` 派生的 AES-192-CBC-PKCS7 + 64 字符平假名 `Crypt64` 解码）
- `Animations/animations.xml`（115 组自定义动画，使用 `MD5(wanqian.xml).ToLower()` 派生的 AES-192-CBC-PKCS7 解码）

### 2. 解 install.lst 清单

```bash
python tools/wanqian-reverse/decrypt_install_lst.py \
  "<整合版>/gamedata/install.lst" out/install.txt
```

得到 MOD 目录下全部文件路径与 CRC。

### 3. 取基础版参考 XML（可选，仅对比基线用）

```bash
python tools/wanqian-reverse/extract_streaming_xml.py \
  "<整合版>/金庸群侠传X_Data/StreamingAssets/xml" \
  out/base_xml
```
