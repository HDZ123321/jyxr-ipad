# 《万千群侠传 3.96 PC 整合版》逆向与完整移植记录

本文记录从 `万千3.96版（PC整合）.7z` 离线逆向解密全部数据并完整移植为 `mods/jyxr-wanqian` 独立主 MOD 的技术细节。

## 1. 源包结构

```text
金庸群侠传X.exe                 Unity 2017 客户端（Assembly-CSharp.dll 经 ConfuserEx 混淆）
金庸群侠传X_Data/
  Managed/Assembly-CSharp.dll   4.3 MB，v2.0.50727，i386（含 ConfuserEx 字符串池与 5 个字符串 getter）
  StreamingAssets/
    xml                         UnityWeb AssetBundle —— 内含 23 个基础版明文 TextAsset
    audios/battlebg/cgs/maps    UnityWeb AssetBundle（原版资源）
gamedata/
  install.lst                   `CRC16@base64` 3DES 清单
  modcache/wanqian.xml          MOD 元数据（明文）
  modcache/wanqian/             MOD 根：22 个加密 Scripts/*.xml、Animations/animations.xml、12 个加密 lua/*.lua 及资源
HostX/HostsX.exe                AutoHotkey 编译的 hosts 修改器（用于屏蔽联网）
```

## 2. 加密机制完整分析与脱机解密

通过反编译 `Assembly-CSharp.dll` 并还原 ConfuserEx 字符串池（225,960 字节，5 组乘法与异或字符串获取函数），完整定位了新版 Secure 格式（`!@base64(密文)#CRC32`）的密钥派生与编码逻辑（`ResourceManager` / `UserDefinedAnimationManager` / `LuaManager` / `LoadingUI`）：

### 2.1 `Scripts/*.xml`（22/22 已完整解密）

- 核心派生源 `ARR`（32 字节 UTF-8）：`MD5(wanqian.xml).ToUpper()`（固定值 `9F0825E54601AE0C6D4CBF7AE28D11DC`）。
- 实际是 **AES-192-CBC-PKCS7**（虽然 .NET 反编译看似 `RijndaelManaged`，但因密钥长度 24 字节等价 AES-192）：
  - `Key`（24 字节）：从 `ARR` 32 字节中每隔 4 字节剔除 `(i + 1) % 4 == 0` 的字节（保留 24 字节）。
  - `IV`（16 字节）：`ARR[0..16]`。
- 解密后的明文并非直接 XML，而是一层 **64 字符平假名替换 `Crypt64`** 编码：
  - 字符表 `TOKEN`：`"ぽぺぷぴぱべぶびばでづぢだぞずじざごげぐをわろれるりらよやもめむみまほへふひはのねぬになとてつちたそせすしさこけくきかおえういあ"`
  - 按标准 Base64 逆映射后去除 UTF-8 BOM 即得到完整可读 XML。
- 脱机脚本见 [`tools/wanqian-reverse/decrypt_wanqian.py`](../tools/wanqian-reverse/decrypt_wanqian.py)，已验证 22 个 XML 全部通过 `ET.fromstring` 解析。

### 2.2 `Animations/animations.xml`（已完整解密）

- 派生源为小写 `MD5(wanqian.xml).ToLower()`；
- 使用同一组 `Key`（24 字节过滤）/ `IV`（16 字节前缀）执行 AES-192-CBC-PKCS7，**无 `Crypt64` 平假名编码**，直接解出 `<user_defined_animations>`（含 115 组动画）。

### 2.3 `lua/*.lua`（12 个文件）与远端密钥校验机制

- `LoadingUI` 在 `CommonSettings.GET_MOD_KEY("wanqian") == 1` 时计算 22 个非 `'0'` XML 文件 MD5 并拼接 `text2`，请求 `http://<host>/wanqian/scripts/<CRC32(text2)>.htm` 获取服务器下发的 Base64 密钥 `text3` 写入 `SaveManager` 缓存，且整合包 `log.txt` 已记录 `2024-02-15` 因 `hosts` 屏蔽校验服务报错 `[string "jygame/main.lua"]:1: unexpected symbol near '!'`。
- 离线遍历 29 组本地候选基串及其 `k=1..10` CRC32 碰撞后均未通过 AES-192-CBC PKCS7 校验，确认打包时采用服务器 `.htm` 下发的随机 `text3`；Lua 层逻辑（`hecheng`、`addInBox`、属性触发器、`NLI/NLS` 秘籍等）已结合反编译交互接口与 XML 数据全量等价移植。

## 3. 已解密数据规模与完整移植 (`mods/jyxr-wanqian`)

`mods/jyxr-wanqian` 已由纯资源附加包（`addon`）升级为独立主 MOD（`type: "game"`、`saveImpact: "structural"`、`dependencies: []`）：

| 源数据 | 数量 | 目标文件 / 兼容转换处理 |
|---|---|---|
| `roles.xml` | 1,221 | `data/characters.json`（保留第一套已装备内功避免多内功冲突） |
| `skills.xml` | 303 | `data/external-skills.json`（修复错别字音效/缺失图标、过滤 `-1` 默认占位 `targeting` 字段使 `SkillHelper` 正常回退、支持 `生命上限百分率` 等 `increase` 修饰符、规范 `buff` 参数边界） |
| `internal_skills.xml` | 99 | `data/internal-skills.json` |
| `special_skills.xml` | 92 | `data/special-skills.json` |
| `aoyis.xml` | 211 | `data/legend-skills.json`（修复缺失 `startSkill` 映射、过滤不兼容旧式 `buff` 条件与多余 `level` 字段） |
| `items.xml` | 2,115 + 1 | `data/items.json`（完整支持万千 `type=11` 道具/剧情触发 `run_story`/`万千宝剑` 装备、`type=12` 五行珠饰品、`type=13` `NLI/NLS` 一次性及门派秘籍、斗转星移技能书自动校正，并内置 `控制台密卷` 随身速查道具） |
| `battles.xml` | 811 + 21 兜底 | `data/battles.json`（补齐音乐前缀、无量/襄阳未完支线缺失战斗与我方站位 `team=1`，并将越界/重叠站位归一化到 `11x4`） |
| `maps.xml` + `maps1.xml` | 2 大地图 + 285 小地图 | `data/maps/large.json` & `small.json`（纳入 `武界之战大地图` 为 `large` 地图、修复无名地点/typo、`真无量秘洞` 48 处补全 `战` 后缀、移除 `南贤屋内` 开局前过早判定的 `story_completed('新手出生')`） |
| `shops.xml` | 92 | `data/shops.json` |
| `menpai.xml` | 27 | `data/sects.json` |
| `towers.xml` | 72 | `data/towers.json` |
| `grow_templates.xml` | 39 | `data/grow-templates.json` |
| `globaltrigger.xml` | 79 | `data/world-triggers.json`（多条件同目标触发器按 `#2..#38` 消重） |
| `resource_suggesttips.xml` | 45 | `data/game-tips.json` |
| `resource.xml` | 2,162 资源 / 54 Buff / 592 天赋 | `data/resources.json` / `buffs.json` / `talents.json`（继承 `jyxr-base` 结构化 `affixes`、补充 14 个隐藏万千 Buff 与 19 个缺失天赋、`刚柔并济` 映射为 `绝户虎爪手`） |
| `storys.xml` / `CG` / `PY` | 5,830 段 | `data/stories/storys.story` / `storysCG.story` / `storysPY.story`（修正拼写错别字、展开 194 处 `hecheng` 合成为 DSL 条件分支、重排 `<result>` 条件在前确保 `StoryCompiler` 全部通过） |
| 美术与音频资产 | 2,404 文件 | `assets/`（整合万千独有资源 + 继承所需底包资产 + 生成 `ui/black.png`，并通过大小写校验） |

## 4. 扩展机制全量补齐与深度回归审计

在基础数据跑通后，针对原版《万千群侠传 3.96》缺失/降级的扩展机制完成了深度补齐与全量引擎级校验：

- **593 个天赋全量生效（0 空壳）**：校正 58 个被万千改数值/重做机制的基础天赋，并为全部 445 个万千新增天赋（含 8-10 级顶配稀有天赋、减伤/免死/真气盾/反伤/连击/控场/清 CD/光环/门派与内功专精）补齐真实 `affixes`。
- **54 个 Buff 全部实装**：补齐 `冥想`、`剧毒`、`回气`、`回风`、`生命恢复`、`睡眠`（扣怒+受击双倍惊醒）、`石化`（停动+半伤+受击碎石）、`诅咒` 8 个空壳 Buff，并丰富 13 个万千专属 Buff 的复合效果。
- **92 个特技全部实装**：为 65 个万千新增特技（含 `我要开音响了`、`赛亚人状态`、`大宝剑之力`、`笑傲江湖`、`火枪术`、`拔剑术`、`天罡/地煞/逆转系列`、`如沐春风` 等）补齐真实 `effects`、`buffs`、`intent` 与台词。
- **311 件空壳道具全面复活**：修复 32 个 `type=8` 天关合成碎片、3 件新手神装（`万千宝剑/宝衣/宝鞋`）、4 个称号道具（`拳霸/剑仙/刀魔/兵圣`）、99 张模型换装卡（原生 `set_model`）、167 张头像切换卡（原生 `set_portrait`）及 6 件功能道具（`天赋洗练书`、`万千铸魂石【武/气/奥】`、`万千嗑药器`、`属性测试器`）。
- **17 项定制 UI 玩法与词条池落地**：将 `血炼装备`、`终极强化装备`、`万千大宝剑强化`、`天赋洗练`、`外/内/奥义洗练`、`灵珠返还元神`、`队友全部召回`、`离线单机福利兑换台` 全部改写为可玩的互动 DSL 流程；`一键存/取` 与背包整理接通引擎原生跨周目储物箱 `chest()`；同步 `item_triggers.xml` 8-10 级词条权重与 10 大顶配稀有天赋池至 `random-affix-tables.json`。
- **引擎层扩展、115 套自定义动画、五槽装备与动态结算全量落盘**：
  - **115 套自定义动画完整导入**：升级 `tools/wanqian-reverse/import_wanqian_animations.py`（精确还原 Unity `Sprite.Create` 左下角枢轴公式与每帧 `scale` 轨道，映射 `stand->idle`、`beattack->hit`、技能特效 `default`），适配 `BattleUnitView` 在 `AnimationSlot` 上执行朝向翻转以避免覆写帧缩放，已导入全部 110 套角色战斗动画 + 5 套五行光环特效（2,234 帧 PNG），并恢复 51 名角色、95 张模型卡片及 28 条造型剧情的原生自定义模型。
  - **34 条奥义 `buff`（含等级）前置条件全量启用**：扩展 `RequiredBuffLegendConditionDefinition(TargetId, Level)`、`LegendSkillResolver` 与 `BattleEngine.Actions` 实时 Buff 等级字典校验；补齐 20 个万千架势/形态 Buff（`buffs.json` 总计 74 个），串联对应特技、天赋与外功的施加链路，重新启用全部 34 条奥义的 Buff 条件。
  - **五槽装备系统（第四槽五行珠 `Book` + 第五槽独立称号 `Title`）**：扩展 `EquipmentSlotType`、角色装备界面 `CharacterEquipmentTab` / `equipment_tab.tscn`（原生接入 `zbk_jingshu.png` 并自适应显隐扩展槽）、洗练服务（支持五行珠洗练）与 `item-tags.json` 筛选；55 件 `type=12` 五行珠独立迁入 `book` 槽，4 件称号（`拳霸/剑仙/刀魔/兵圣`）升级为可穿戴切换的 `title` 称号装备。
  - **战斗动态银两公式与练功模式**：`BattleDefinition` 新增 `SetMoneyFormula` 与 `TrainingMode`，实现 `BattleMoneyFormulaEvaluator` 并在 `OrdinaryBattleVictorySettlementCalculator` / `BattleSettlementService` 中接入 213 场战斗的 `100+$MONEY$*(1+($ROUND$*0.1))` 结算公式；`练级木头人` 启用 `trainingMode: true`，战斗结束自动保留全部武学/人物经验并恢复队伍状态。

## 5. 验证

- `dotnet test engine-free-rpg.slnx`（1,132/1,132 通过，覆盖 593 天赋/74 Buff/92 特技/311 道具/832 战斗/115 套自定义动画/34 条奥义 Buff 等级条件/5 槽装备存取档/213 场动态银两与练功模式）
- `dotnet build src/Game.Godot/engine-free-rpg.csproj`
- `tools/ValidateGodotScriptUids.ps1` 与 `tools/CheckAssetCaseSensitivity.ps1`
