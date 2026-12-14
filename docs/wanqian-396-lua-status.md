# 万千 3.96 — 12 个 lua 的解密状态与密钥链

这份记录把 `gamedata/modcache/wanqian/lua/*.lua` 的解密问题收敛到一个未知量上：`cRC`。

## 容器格式

```
!@<base64 ciphertext>#<crc32 of plaintext, decimal>
```

`crc32` 是**明文**的 CRC32，等于自带的验证 oracle —— 解密结果可以立刻自证，不需要肉眼判断。

## 密钥推导链（IL 级证据）

从 `Assembly-CSharp.dll`（ConfuserEx 混淆）反编译后，`JyGame.SaveManager` 里有三个关键方法：

| 方法 | 作用 |
|---|---|
| `SaveManager.crcm(string)` | 旧格式：`Split('@')` → `m()` → `CRC16_C` 校验 |
| `SaveManager.m(string)` | MD5→3DES-ECB-PKCS7，key = `<Module>.<string>(357107458u)` = `$t611@mods` |
| `SaveManager.‭⁪⁪⁯‫‭​‎⁯⁫⁪‪‍‌‍‭‏‬⁯‮...` | 新格式素材派生，取 `persistentDataPath/modcache/<modkey>.xml` 的哈希 |

素材方法的 IL 序列（`D:/tmp/qw396/tool4/Q.cs` 输出）：

```
IL_0068  CommonSettings::get_persistentDataPath()
IL_0072  <string>(3495359120u) = "/modcache/"
IL_0077  GlobalData::get_CurrentMod(); ldfld ModInfo::key
IL_0086  <string>(1476108175u) = ".xml"
IL_008B  SaveManager::Path.Combine(4 args)
IL_00D1  FileStream::.ctor(path, FileMode.Open|Create)
IL_0107  MD5CryptoServiceProvider()
IL_010D  ComputeHash(HashAlgorithm, Stream)
IL_019C  Encoding::get_UTF8(); GetString(...)
IL_0230  <string>(format) + Byte::ToString(String) + StringBuilder::Append   ← hex 化
IL_0255  String::Substring(Int32, Int32)
IL_026F  Encoding::get_UTF8(); GetBytes(String)
IL_027E  Convert::ToBase64String(Byte[])
```

合并 `dec5.decompiled.cs:39071` 的 `text3.Length > 32 → Substring(0,32)`：

```python
b64hex32 = base64(utf8(hex(md5("gamedata/modcache/wanqian.xml"))[:32]))
key      = utf8((str(cRC) + b64hex32)[:32])          # 32 bytes → AES-256
```

`b64hex32` 是常量：

```
OWYwODI1ZTU0NjAxYWUwYzZkNGNiZjdhZTI4ZDExZGM=
```

`cRC` 来自 `dec5.decompiled.cs:38826` 的 `F_200d(...)`：

```csharp
text = <string>(2426281661u) + ...            // "http://" + rz.protect-file.com/...
try   { var w = new WWW(text); s = Convert.ToBase64String(UTF8.GetBytes(w.text)); }
catch { s = Tools.GetRandom(1000.0, 2000.0).ToString(); }
cRC = CRC32.GetCRC32(Encoding.UTF8.GetBytes(s));
```

`rz.protect-file.com` 已下线（`strpool.bin` offset 36551 可实证该域名），所以 `cRC` 是唯一未知量。

## 已排除的假设

| 假设 | 规模 | 结果 |
|---|---|---|
| 素材 hash × 变换 × AES/3DES 模式 | 175 343 | 0 命中 |
| 再加密文切分（去头 16 / 反尾 6 / 拼接） | 300 580 | 0 命中 |
| `cRC = CRC32(str(i))`，i ∈ [0, 300000] 及小数形 | 903 636 | 0 命中 |
| 旧 3DES `$t611@mods` | — | 解出 install.lst，解 lua 是乱码 |
| 社区 4 组 key（ver111/119/122/20230909） | — | 0 命中 |
| 运行时内存 154 348 条 ASCII 串 × 滑窗 | 2 798 362 | 0 命中 |

`gamedata/install.lst` 已完全解密（1299 字节）—— 里面只有 34 个路径，**没有 key、没有 cRC**。

## 密文结构线索

12 个 lua 的密文首 16 字节：

```
AI.lua / skill.lua / test.lua : dd 5d 4f 34 b1 c8 d9 48 52 b6 02 d0 f7 1c 6a 62
rollrole.lua                  : dd 5d 4f 34 b1 c8 d9 48 52 b6 02 d0 f7 1c 65 6a
```

前 15 字节完全相同，第 16 字节分叉。ECB 下首块应全同，CBC 下首块由 IV 决定也应全同 —— 因此**不是块密码 ECB/CBC 的常规排布**，更像流式（XOR keystream）或 IV 由密文尾部派生（见 `F_200d` 的 `array4[array5.Length + num12] = (byte)array[0][array[0].Length - 1 - num12]`，`num12 < 6`，把密文末尾 6 字节反转写进 IV）。

`main.lua` 与 `main.lua000` 字节级完全一致（均 34 765 字节），确认同一 key、同一 IV 来源。

## 拿到 key 之后

`tools/wanqian-reverse/decrypt_modfile.py` 已经就绪，它会自动枚举
ECB / CBC(zero | key[:16] | md5(key) | key[:26]+rev(ct[-6:]) | ct[:16]) / xor-stream，
并用文件尾的 CRC32 自校验，不需要再猜模式：

```bash
py -3 tools/wanqian-reverse/decrypt_modfile.py \
  "gamedata/modcache/wanqian/lua/AI.lua" \
  --materials "gamedata/modcache/wanqian.xml" --crc <cRC值>
```

或者直接给 32 字符 key：

```bash
py -3 tools/wanqian-reverse/decrypt_modfile.py AI.lua --key 'THE32CHARACTERKEY'
```

## 未解部分的影响面

`maps1.xml`（181 005 字节）是 22 个加密 XML 里唯一在 `StreamingAssets/xml` bundle 中没有明文对应的；其余 21 个 XML 已从 UnityWeb（5.1.3f1 LZMA）bundle 中取出**未加密明文**，见 `tools/wanqian-reverse/extract_streaming_xml.py`。

12 个 lua 是**战斗/技能/AI 逻辑**，`jyxr-ipad` 的引擎是 C#（`engine-free-rpg`），不执行 lua，所以这批文件的实际用途是「读逻辑 → 手写成 C# 规则」，而不是直接加载。当前 `mods/jyxr-wanqian` 已按纯资源包交付（772 文件 / 92.1 MB），不依赖 lua。
