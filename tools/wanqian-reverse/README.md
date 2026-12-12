# wanqian-reverse

从《金庸群侠传X 万千群侠传 3.96 PC 整合版》提取数据的脚本集。
完整结论与背景见 [`docs/wanqian-396-reverse.md`](../../docs/wanqian-396-reverse.md)。

## 依赖

```bash
pip install UnityPy pycryptodome
```

## 用法

### 1. 取基础数据表（明文 XML）

```bash
python tools/wanqian-reverse/extract_streaming_xml.py \
  "<整合版>/金庸群侠传X_Data/StreamingAssets/xml" \
  out/xml
```

AssetBundle 内 23 个 TextAsset 全部是未加密 XML，可直接喂给
`jyx-legacy-data/scripts/` 与 `tools/StoryXmlConverter`。

### 2. 解 install.lst 清单

```bash
python tools/wanqian-reverse/decrypt_install_lst.py \
  "<整合版>/gamedata/install.lst" out/install.txt
```

得到 MOD 目录下全部文件路径与 CRC。

### 3. MOD Scripts（`!@...#CRC32`）

尚未脱机解密：新版 Secure XML 的密钥由客户端运行时取得（缓存为空时向
`rz.protect-file.com` 请求，整合版用 hosts 屏蔽该域名）。已穷举的密钥与模式见
文档第 2.2 节，均不成立。

要拿到这批 XML，需要运行时 hook `JyGame.LoadResource<T>()` 落盘，
或复现其远程密钥响应。拿到明文后按常规 MOD 迁移流程转换即可。
