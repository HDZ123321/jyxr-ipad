# 《万千群侠传 3.96 PC 整合版》逆向记录

本文记录从 `万千3.96版（PC整合）.7z` 提取数据、并移植进本项目的完整过程与结论，供后续补齐数据表时复用。

## 1. 源包结构

```
金庸群侠传X.exe                 Unity 2017 客户端（Assembly-CSharp.dll 经 ConfuserEx 混淆）
金庸群侠传X_Data/
  Managed/Assembly-CSharp.dll   4.3 MB，v2.0.50727，i386
  StreamingAssets/
    xml                         UnityWeb AssetBundle —— 内含 23 个明文 TextAsset ★
    audios/battlebg/cgs/maps    UnityWeb AssetBundle（资源）
  Resources/  Plugins/  Mono/    Unity 运行库
gamedata/
  install.lst                   `CRC16@base64` 3DES 清单（可解）
  modcache/wanqian.xml          MOD 元数据（明文）
  modcache/wanqian/             MOD 根：22 个加密 XML + 明文资源
HostX/HostsX.exe                AutoHotkey 编译的 hosts 修改器（非解密器）
```

`install.lst` 解开后是完整的资源清单，列出 `modcache/wanqian/**` 全部文件与 CRC。

## 2. 两种加密格式

### 2.1 旧格式：`CRC16@base64`

`install.lst` 使用。算法（`JyGame.SaveManager`）：

```
key    = MD5("<Module>.<string>(357107458u)") = MD5("$t611@mods")
plain  = 3DES-ECB-PKCS7(base64decode(payload), K1=K2=K3=key[0:16])
校验    = CRC16_C(plain) == 头部 CRC16
```

### 2.2 新格式（Secure XML）：`!@base64(密文)#CRC32`

`gamedata/modcache/wanqian/Scripts/*.xml`、`Animations/animations.xml`、`lua/*.lua` 使用：

```
文件 = "!" + "@" + base64(密文) + "#" + CRC32(明文) 十进制
```

`JyGame` 的 `LoadResource<T>()` 依据 `GlobalData.CurrentMod.oldenc` 分派：

- `oldenc=true` → `SaveManager.crcm()`（2.1 的算法）
- `oldenc=false` → 新版解密器，密钥来自静态缓存 `Encoding.UTF8.GetBytes(text3)`；
  缓存为 `null` 时走 WWW 请求拉取（整合版说明要求把 `rz.protect-file.com`
  指向 `127.0.0.1` 即为屏蔽该请求）。

密文非 ECB（8/16 字节分组无重复），亦非 AES/3DES 的上述任一已知密钥组合；
已穷举 `MD5(池内全部字符串)` × {AES-128/192/256, 3DES, DES} × {ECB, CBC} × {iv=0, iv=key, iv=密文头}
以及社区工具 `JinYongXLuaTool` 的四组历史密钥，均不匹配。脱机解密需要：
运行时挂接 `Assembly-CSharp` 的该解密器，或复现其远程密钥响应。

## 3. 绕过加密：从 AssetBundle 取明文

`金庸群侠传X_Data/StreamingAssets/xml` 是 UnityWeb（5.x）AssetBundle，内含
**23 个明文 TextAsset**，正好覆盖基础数据表：

| TextAsset | 大小 | TextAsset | 大小 |
|---|---|---|---|
| storys | 1 247 587 | roles | 349 333 |
| maps | 333 809 | animations | 239 584 |
| battles | 218 130 | storysPY | 197 410 |
| resource | 172 341 | items | 99 841 |
| skills | 97 297 | storysLudingji | 58 961 |
| aoyis | 36 044 | internal_skills | 27 346 |
| storysCG | 22 638 | towers | 12 875 |
| shops | 12 872 | resource_suggesttips | 12 077 |
| special_skills | 7 971 | menpai | 5 495 |
| item_triggers | 4 120 | globaltrigger | 4 157 |
| grow_templates | 2 940 | newbie | 2 099 |
| touch | 869 | | |

提取方式见 `tools/wanqian-reverse/extract_streaming_xml.py`（UnityPy）。

注意：bundle 内是**基础版**数据；MOD 目录里的加密文件体积约为其 9–19 倍，
说明 `wanqian` 在此基础上做了大量扩充，那部分内容仍在加密文件中。

## 4. ConfuserEx 字符串表（用于读懂解密器）

`Assembly-CSharp.dll` 无法被桌面 CLR 加载（`BadImageFormatException`），
但 ILSpy 可正常反编译。字符串池还原步骤：

1. `<Module>.<string>(uint)`：`id = (id * 687703587) ^ 0x1FA125DD`，
   高 2 位是类型，`id & 0x3FFFFFFF` 是池内偏移（4 字节小端长度 + 数据）。
2. 池本体在静态字段的 FieldRVA 数据里（59008 字节），先用 XOR/PRNG 流解开，
   再按 `props(5) + size(8LE) + data` 交给 LZMA（`FORMAT_ALONE`）解压，
   得到 225 960 字节字符串池。
3. 该 index 与字符串池对照表可用 `tools/wanqian-reverse/dump_strings.py` 生成。

## 5. 已完成的移植

`mods/jyxr-wanqian` 收录 MOD 目录中全部**明文**资源，且只取 `jyxr-base` 中不存在的文件名：

| 源目录 | 目标 | 新增 |
|---|---|---|
| Heads | assets/art/head | 511 |
| Icons | assets/art/icon | 16 |
| Items | assets/art/item | 135 |
| Maps | assets/art/map | 75 |
| BattleBg | assets/art/battle_bg | 2 |
| Audios | assets/audio | 33 |

合计 772 个文件。`Animations/`（117 个帧目录）、`UI/`（15）、`Videos/`（2）
在客户端资源协议中暂无对应目录，未纳入。

## 6. 后续可做的

1. 用 Mono/Unity 运行客户端并 hook `LoadResource<T>`，把 22 个解密后 XML 落盘，
   再用 `jyx-legacy-data/scripts/` 与 `tools/StoryXmlConverter` 转成 MOD 数据。
2. 或抓取 `rz.protect-file.com` 的密钥响应，复现 2.2 的算法。
3. 拿到明文后，`jyxr-wanqian` 从纯资源包升级为 `saveImpact: gameplay` 的数据 MOD。
